using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Configuration;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Models;
using AiAgetnsWorkflowV2.Plugins;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Declarative.Functions;

/// <summary>
/// Five-role research pipeline backed by Microsoft.Agents.AI agents:
/// Clarifier (interactive, console-permitting) → Planner (structured plan) → N×Researcher
/// (parallel web search via google_search) → Critic (gap analysis) → Synthesizer
/// (final markdown report).
/// </summary>
/// <remarks>
/// Ported from MagenticWorkflowApp.Services.DeepResearchOrchestrator (V1, 703 lines). Pipeline
/// order, tolerant JSON parsing and session persistence are unchanged. See task-8-report.md for
/// the full list of adaptations this port required (agent construction, tool wiring, activity
/// logging, interactive-console gating).
/// </remarks>
public sealed class DeepResearchOrchestrator
{
    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Regex JsonArrayRegex = new(@"\[\s*[\s\S]*\]", RegexOptions.Compiled);
    private static readonly Regex JsonObjectRegex = new(@"\{\s*[\s\S]*\}", RegexOptions.Compiled);

    private readonly IOllamaChatClientFactory chatClientFactory;
    private readonly SerperSearchPlugin googleSearch;
    private readonly ContextBudgetConfiguration budget;
    private readonly ILoggerFactory loggerFactory;
    private readonly ILogger<DeepResearchOrchestrator> logger;

    public DeepResearchOrchestrator(
        IOllamaChatClientFactory chatClientFactory,
        SerperSearchPlugin googleSearch,
        ContextBudgetConfiguration budget,
        ILoggerFactory loggerFactory,
        ILogger<DeepResearchOrchestrator> logger)
    {
        this.chatClientFactory = chatClientFactory;
        this.googleSearch = googleSearch;
        this.budget = budget;
        this.loggerFactory = loggerFactory;
        this.logger = logger;
    }

    public async Task<string> RunAsync(string topic, DeepResearchConfiguration config, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            throw new WorkflowValidationException("DeepResearch requires a non-empty topic.");
        }

        Directory.CreateDirectory(config.SessionsDir);
        Directory.CreateDirectory(config.ReportsDir);

        var sessionId = string.IsNullOrWhiteSpace(config.ResumeSessionId)
            ? Guid.NewGuid().ToString("N")
            : config.ResumeSessionId!;
        var sessionPath = Path.Combine(config.SessionsDir, $"research-{sessionId}.json");

        var searchTools = new AITool[] { this.googleSearch.AsAIFunction() };

        // Every agent shares one Ollama client (matches AgentCatalog); the four persistent roles
        // additionally get a second TokenTrimmingChatClient layered on top with ChatReducerWindow
        // as historyWindowOverride (its 4th ctor parameter). Layering — rather than widening
        // IOllamaChatClientFactory's surface for this one caller — keeps Task 2's factory
        // untouched: the outer wrapper trims to the smaller window first, so the inner
        // (default-window) wrapper it delegates to is always already within its own bound and a
        // no-op. Researchers get no override, matching V1 (only the four persistent roles did).
        var researcherClient = this.chatClientFactory.Create();
        var roleClient = new TokenTrimmingChatClient(
            researcherClient,
            () => this.budget,
            this.loggerFactory.CreateLogger<TokenTrimmingChatClient>(),
            historyWindowOverride: config.ChatReducerWindow);

        var clarifier = this.BuildAgent(roleClient, config.Clarifier, searchTools);
        var planner = this.BuildAgent(roleClient, config.Planner, tools: null);
        var critic = this.BuildAgent(roleClient, config.Critic, tools: null);
        var synthesizer = this.BuildAgent(roleClient, config.Synthesizer, tools: null);

        var envelope = await LoadEnvelopeAsync(sessionPath, cancellationToken).ConfigureAwait(false);

        var clarifierSession = await ResumeOrCreateSessionAsync(clarifier, envelope?.Clarifier, cancellationToken).ConfigureAwait(false);
        var plannerSession = await ResumeOrCreateSessionAsync(planner, envelope?.Planner, cancellationToken).ConfigureAwait(false);
        var criticSession = await ResumeOrCreateSessionAsync(critic, envelope?.Critic, cancellationToken).ConfigureAwait(false);
        var synthSession = await ResumeOrCreateSessionAsync(synthesizer, envelope?.Synthesizer, cancellationToken).ConfigureAwait(false);

        this.logger.LogInformation(
            "DeepResearch session {SessionId} ({State})", sessionId, envelope is null ? "new" : "resumed");

        // 1. Clarifier — interactive dialog (with google_search to pre-scope the topic). Only runs
        // when the console can actually read a reply: a non-interactive host (Console.IsInputRedirected,
        // e.g. this function invoked from a service or CI run) would otherwise hang forever on
        // Console.ReadLine — the worst failure mode in this project, indistinguishable from a slow run.
        string refinedTopic;
        if (IsConsoleInteractive())
        {
            refinedTopic = await this.RunClarifierLoopAsync(
                clarifier, clarifierSession, topic, config.MaxClarifierTurns, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            this.logger.LogInformation("Console is non-interactive — skipping Clarifier dialog, using topic as-is");
            refinedTopic = topic;
        }

        // 2. Planner — produce a list of sub-questions
        var planItems = await this.RunPlannerAsync(planner, plannerSession, refinedTopic, cancellationToken).ConfigureAwait(false);

        // 3-4. Research → Critic loop (max iterations)
        var allFindings = new List<ResearchFinding>();
        var lastCriticReport = string.Empty;

        var currentItems = planItems;
        for (int iter = 0; iter < config.MaxResearchIterations; iter++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            this.logger.LogInformation("Research iteration {Iteration}/{Max}", iter + 1, config.MaxResearchIterations);

            var iterFindings = await this.RunResearchersAsync(
                researcherClient, config.Researcher, searchTools, currentItems,
                config.MaxParallelResearchers, cancellationToken).ConfigureAwait(false);

            // Critic sees only this iteration's findings in full; earlier iterations are
            // compressed into a one-line-per-finding digest to keep the prompt bounded.
            var previousDigest = BuildFindingsDigest(allFindings);
            allFindings.AddRange(iterFindings);

            lastCriticReport = await this.RunCriticAsync(
                critic, criticSession, iterFindings, previousDigest, cancellationToken).ConfigureAwait(false);

            if (CriticIsDone(lastCriticReport))
            {
                this.logger.LogInformation("Critic accepts coverage — proceeding to synthesis");
                break;
            }

            // Otherwise extract gap items and continue if iterations remain.
            var gapItems = ExtractGapItems(lastCriticReport);
            if (gapItems.Count == 0 || iter == config.MaxResearchIterations - 1)
            {
                break;
            }

            currentItems = gapItems;
        }

        // 5. Synthesizer
        var report = await this.RunSynthesizerAsync(
            synthesizer, synthSession, refinedTopic, allFindings, lastCriticReport, this.budget, cancellationToken).ConfigureAwait(false);

        // Persist outputs.
        var reportPath = Path.Combine(config.ReportsDir, $"research-{sessionId}.md");
        await File.WriteAllTextAsync(reportPath, report, cancellationToken).ConfigureAwait(false);

        envelope = new SessionEnvelope
        {
            SessionId = sessionId,
            RefinedTopic = refinedTopic,
            Plan = planItems,
            Findings = allFindings,
            CriticReport = lastCriticReport,
            Clarifier = await clarifier.SerializeSessionAsync(clarifierSession, cancellationToken: cancellationToken).ConfigureAwait(false),
            Planner = await planner.SerializeSessionAsync(plannerSession, cancellationToken: cancellationToken).ConfigureAwait(false),
            Critic = await critic.SerializeSessionAsync(criticSession, cancellationToken: cancellationToken).ConfigureAwait(false),
            Synthesizer = await synthesizer.SerializeSessionAsync(synthSession, cancellationToken: cancellationToken).ConfigureAwait(false),
        };

        await File.WriteAllTextAsync(sessionPath,
            JsonSerializer.Serialize(envelope, EnvelopeJsonOptions),
            cancellationToken).ConfigureAwait(false);

        this.logger.LogInformation(
            "DeepResearch complete. Report: {ReportPath}, Session: {SessionPath}",
            Path.GetFullPath(reportPath), Path.GetFullPath(sessionPath));

        return report;
    }

    // ──────────────────────────────────────────────────────────────────────
    // Stages
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// True when Console.ReadLine can plausibly return a real answer. False for redirected/absent
    /// stdin (services, CI, non-interactive InvokeFunctionTool callers) — the Clarifier dialog is
    /// skipped in that case instead of hanging forever on a read that will never complete.
    /// </summary>
    private static bool IsConsoleInteractive()
    {
        try
        {
            return !Console.IsInputRedirected;
        }
        catch (IOException)
        {
            // No console attached at all (e.g. some service hosts) — treat as non-interactive.
            return false;
        }
    }

    private AIAgent BuildAgent(
        IChatClient client, AgentDefinition definition, IReadOnlyList<AITool>? tools, string? nameOverride = null)
    {
        var agentOptions = new ChatClientAgentOptions
        {
            Name = nameOverride ?? definition.Name,
            Description = definition.Description,
            ChatOptions = new ChatOptions
            {
                Instructions = definition.Instructions,
                Temperature = definition.Temperature,
                MaxOutputTokens = definition.MaxOutputTokens,
                Tools = tools is { Count: > 0 } ? tools.ToList() : null,
            },
        };
        return client.AsAIAgent(agentOptions, this.loggerFactory, services: null);
    }

    private async Task<string> RunClarifierLoopAsync(
        AIAgent clarifier, AgentSession session, string initialTopic, int maxTurns, CancellationToken ct)
    {
        this.logger.LogInformation("Stage 1/5: Clarifier");

        var prompt = "INITIAL_TOPIC: " + initialTopic;
        for (int turn = 0; turn < maxTurns; turn++)
        {
            ct.ThrowIfCancellationRequested();
            var response = await clarifier.RunAsync(prompt, session, cancellationToken: ct).ConfigureAwait(false);
            var text = response.Text ?? string.Empty;

            Console.WriteLine();
            Console.WriteLine($"[Clarifier] {text}");
            this.logger.LogInformation("Clarifier turn {Turn}: {Text}", turn + 1, text);

            var readyIdx = text.IndexOf("READY:", StringComparison.OrdinalIgnoreCase);
            if (readyIdx >= 0)
            {
                var refined = text[(readyIdx + "READY:".Length)..].Trim();
                if (string.IsNullOrWhiteSpace(refined)) refined = initialTopic;
                this.logger.LogInformation("Topic refined: {Topic}", refined);
                return refined;
            }

            Console.Write("you> ");
            var userInput = await ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(userInput))
            {
                // Empty answer signals "use the topic as-is".
                return initialTopic;
            }
            prompt = userInput;
        }

        this.logger.LogWarning("Reached MaxClarifierTurns without READY — using last user input as topic");
        return prompt;
    }

    private async Task<List<ResearchPlanItem>> RunPlannerAsync(
        AIAgent planner, AgentSession session, string refinedTopic, CancellationToken ct)
    {
        this.logger.LogInformation("Stage 2/5: Planner");

        var prompt =
            "Decompose the topic into 3-6 specific sub-questions for web research. " +
            "Return ONLY a strict JSON array of objects with shape " +
            "{\"subQuestion\": string, \"searchHints\": [string]}." +
            "\n\nTOPIC:\n" + refinedTopic;

        var response = await planner.RunAsync(prompt, session, cancellationToken: ct).ConfigureAwait(false);
        var text = response.Text ?? string.Empty;

        var items = TolerantParseList<ResearchPlanItem>(text);
        // Normalize: LLMs sometimes omit fields, leaving SearchHints null even after deserialization.
        items = items.Select(i => i with { SearchHints = i.SearchHints ?? new List<string>() }).ToList();

        if (items.Count == 0)
        {
            // Fallback: treat the refined topic as a single sub-question.
            items = new List<ResearchPlanItem>
            {
                new ResearchPlanItem { SubQuestion = refinedTopic }
            };
        }

        this.logger.LogInformation("Planner produced {Count} sub-question(s)", items.Count);
        return items;
    }

    private async Task<List<ResearchFinding>> RunResearchersAsync(
        IChatClient client,
        AgentDefinition template,
        IReadOnlyList<AITool> tools,
        IReadOnlyList<ResearchPlanItem> items,
        int maxParallelism,
        CancellationToken ct)
    {
        this.logger.LogInformation("Stage 3/5: Researchers ({Count} parallel)", items.Count);

        var bag = new ConcurrentBag<ResearchFinding>();
        var degree = Math.Max(1, maxParallelism);

        await Parallel.ForEachAsync(
            items,
            new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = ct },
            async (item, token) =>
            {
                var slug = Slug(item.SubQuestion);
                var researcher = this.BuildAgent(client, template, tools, nameOverride: $"{template.Name}-{slug}");

                var session = await researcher.CreateSessionAsync(cancellationToken: token).ConfigureAwait(false);

                var hintList = item.SearchHints ?? new List<string>();
                var hints = hintList.Count > 0
                    ? "\nHINTS: " + string.Join("; ", hintList)
                    : string.Empty;

                var prompt =
                    "SUB_QUESTION: " + item.SubQuestion + hints +
                    "\n\nUse the google_search tool one or more times to gather sources, then return " +
                    "ONLY a strict JSON object {\"summary\": string, \"sources\": [{\"title\": string, \"url\": string, \"snippet\": string}]}.";

                try
                {
                    var resp = await researcher.RunAsync(prompt, session, cancellationToken: token).ConfigureAwait(false);
                    var text = resp.Text ?? string.Empty;

                    var finding = ParseFinding(text, item);
                    bag.Add(finding);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this.logger.LogError(ex, "Researcher failed for sub-question '{Q}'", item.SubQuestion);
                    bag.Add(new ResearchFinding(item.SubQuestion, new List<ResearchSource>(),
                        $"(researcher failed: {ex.Message})"));
                }
            }).ConfigureAwait(false);

        var findings = bag.ToList();
        this.logger.LogInformation("Collected {Count} finding(s)", findings.Count);
        return findings;
    }

    private async Task<string> RunCriticAsync(
        AIAgent critic, AgentSession session, IReadOnlyList<ResearchFinding> newFindings,
        string previousDigest, CancellationToken ct)
    {
        this.logger.LogInformation("Stage 4/5: Critic");

        var prompt =
            "Evaluate the research coverage for the topic. Score 0-10. " +
            "If the score is >= 8, reply ONLY with the literal string \"OK\". " +
            "Otherwise reply ONLY with a JSON array of {subQuestion, searchHints} objects " +
            "describing the gaps that should be researched in the next iteration." +
            (string.IsNullOrEmpty(previousDigest)
                ? string.Empty
                : "\n\nPREVIOUSLY_RESEARCHED (digest, one line per finding):\n" + previousDigest) +
            "\n\nNEW_FINDINGS (this iteration):\n" + JsonSerializer.Serialize(newFindings, EnvelopeJsonOptions);

        var resp = await critic.RunAsync(prompt, session, cancellationToken: ct).ConfigureAwait(false);
        var text = resp.Text ?? string.Empty;

        this.logger.LogInformation("Critic verdict: {Verdict}", Truncate(text, 600));
        return text;
    }

    private async Task<string> RunSynthesizerAsync(
        AIAgent synthesizer, AgentSession session, string refinedTopic,
        IReadOnlyList<ResearchFinding> findings, string criticReport,
        ContextBudgetConfiguration budgetConfig, CancellationToken ct)
    {
        this.logger.LogInformation("Stage 5/5: Synthesizer");

        // Budget-based selection: newest findings first, up to ~60% of the input budget;
        // the rest is represented by a one-line digest so the report can still mention it.
        var selected = SelectFindingsWithinBudget(findings, budgetConfig, out var omitted);
        if (omitted.Count > 0)
        {
            this.logger.LogWarning(
                "Synthesizer input over budget: {Omitted} of {Total} findings compressed to a digest",
                omitted.Count, findings.Count);
        }

        var sb = new StringBuilder();
        sb.AppendLine("TOPIC: " + refinedTopic);
        sb.AppendLine();
        sb.AppendLine("FINDINGS (JSON):");
        sb.AppendLine(JsonSerializer.Serialize(selected, EnvelopeJsonOptions));
        sb.AppendLine();
        if (omitted.Count > 0)
        {
            sb.AppendLine("OMITTED_FINDINGS_DIGEST (one line each, full text did not fit the budget):");
            sb.AppendLine(BuildFindingsDigest(omitted));
            sb.AppendLine();
        }
        if (!string.IsNullOrWhiteSpace(criticReport))
        {
            sb.AppendLine("CRITIC_REPORT:");
            sb.AppendLine(criticReport);
            sb.AppendLine();
        }
        sb.AppendLine(
            "Produce a final markdown report with: " +
            "an introduction, one section per sub-question, inline citations [n] referring " +
            "to a Sources list at the end (n = 1..N over unique URLs).");

        var resp = await synthesizer.RunAsync(sb.ToString(), session, cancellationToken: ct).ConfigureAwait(false);
        var text = resp.Text ?? "(no synthesis produced)";
        return text;
    }

    // ──────────────────────────────────────────────────────────────────────
    // Persistence
    // ──────────────────────────────────────────────────────────────────────

    private static async Task<SessionEnvelope?> LoadEnvelopeAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var raw = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<SessionEnvelope>(raw, EnvelopeJsonOptions);
        }
        catch (JsonException)
        {
            // Corrupt envelope — start fresh.
            return null;
        }
    }

    private static async Task<AgentSession> ResumeOrCreateSessionAsync(
        AIAgent agent, JsonElement? state, CancellationToken ct)
    {
        if (state is JsonElement element && element.ValueKind != JsonValueKind.Undefined && element.ValueKind != JsonValueKind.Null)
        {
            try
            {
                return await agent.DeserializeSessionAsync(element, cancellationToken: ct).ConfigureAwait(false);
            }
            catch
            {
                // Fall through to fresh session if old state is incompatible.
            }
        }
        return await agent.CreateSessionAsync(cancellationToken: ct).ConfigureAwait(false);
    }

    private sealed class SessionEnvelope
    {
        public string SessionId { get; set; } = string.Empty;
        public string RefinedTopic { get; set; } = string.Empty;
        public List<ResearchPlanItem> Plan { get; set; } = new();
        public List<ResearchFinding> Findings { get; set; } = new();
        public string CriticReport { get; set; } = string.Empty;
        public JsonElement? Clarifier { get; set; }
        public JsonElement? Planner { get; set; }
        public JsonElement? Critic { get; set; }
        public JsonElement? Synthesizer { get; set; }
    }

    // ──────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────

    private static List<T> TolerantParseList<T>(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<T>();
        try
        {
            return JsonSerializer.Deserialize<List<T>>(text, EnvelopeJsonOptions) ?? new List<T>();
        }
        catch (JsonException) { /* fall through */ }

        var match = JsonArrayRegex.Match(text);
        if (match.Success)
        {
            try
            {
                return JsonSerializer.Deserialize<List<T>>(match.Value, EnvelopeJsonOptions) ?? new List<T>();
            }
            catch (JsonException) { /* ignore */ }
        }
        return new List<T>();
    }

    private static ResearchFinding ParseFinding(string text, ResearchPlanItem item)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ResearchFinding(item.SubQuestion, new List<ResearchSource>(), "(empty response)");
        }

        // Try parsing as a strict object first.
        var candidate = ExtractObjectJson(text);
        if (candidate is not null)
        {
            try
            {
                using var doc = JsonDocument.Parse(candidate);
                var root = doc.RootElement;
                var summary = root.TryGetProperty("summary", out var s) && s.ValueKind == JsonValueKind.String
                    ? s.GetString() ?? string.Empty : string.Empty;
                var sources = new List<ResearchSource>();
                if (root.TryGetProperty("sources", out var srcEl) && srcEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var src in srcEl.EnumerateArray())
                    {
                        var title = src.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? string.Empty : string.Empty;
                        var url = src.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? string.Empty : string.Empty;
                        var snippet = src.TryGetProperty("snippet", out var sn) && sn.ValueKind == JsonValueKind.String ? sn.GetString() ?? string.Empty : string.Empty;
                        if (!string.IsNullOrWhiteSpace(url))
                        {
                            sources.Add(new ResearchSource(title, url, snippet));
                        }
                    }
                }
                return new ResearchFinding(item.SubQuestion, sources, summary);
            }
            catch (JsonException) { /* ignore */ }
        }

        // Fallback: keep raw text as the summary, no sources.
        return new ResearchFinding(item.SubQuestion, new List<ResearchSource>(), text);
    }

    private static string? ExtractObjectJson(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith("{") && trimmed.EndsWith("}"))
        {
            return trimmed;
        }
        var match = JsonObjectRegex.Match(text);
        return match.Success ? match.Value : null;
    }

    private static bool CriticIsDone(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim().Trim('\'', '"');
        return trimmed.Equals("OK", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("OK", StringComparison.OrdinalIgnoreCase) && trimmed.Length <= 4;
    }

    private static List<ResearchPlanItem> ExtractGapItems(string text)
    {
        var items = TolerantParseList<ResearchPlanItem>(text);
        return items
            .Where(i => !string.IsNullOrWhiteSpace(i.SubQuestion))
            .Select(i => i with { SearchHints = i.SearchHints ?? new List<string>() })
            .ToList();
    }

    private static string Slug(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "q";
        var sb = new StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (ch == ' ' || ch == '-' || ch == '_')
            {
                if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            if (sb.Length >= 24) break;
        }
        return sb.Length == 0 ? "q" : sb.ToString().Trim('-');
    }

    private static string Truncate(string s, int maxLength)
        => string.IsNullOrEmpty(s) || s.Length <= maxLength ? s ?? string.Empty : s.Substring(0, maxLength) + "…";

    /// <summary>One line per finding: sub-question, source count, summary head.</summary>
    internal static string BuildFindingsDigest(IReadOnlyList<ResearchFinding> findings)
    {
        if (findings.Count == 0) return string.Empty;
        var sb = new StringBuilder();
        foreach (var f in findings)
        {
            sb.Append("- ").Append(f.SubQuestion)
              .Append(" (").Append(f.Sources.Count).Append(" sources): ")
              .AppendLine(Truncate(f.Summary.ReplaceLineEndings(" "), 120));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// Keeps the newest findings whose serialized size fits ~60% of MaxInputTokens;
    /// older overflow goes to <paramref name="omitted"/> (original order preserved in both).
    /// </summary>
    internal static List<ResearchFinding> SelectFindingsWithinBudget(
        IReadOnlyList<ResearchFinding> findings,
        ContextBudgetConfiguration budget,
        out List<ResearchFinding> omitted)
    {
        var limit = (int)(budget.MaxInputTokens * 0.6);
        var selected = new List<ResearchFinding>();
        omitted = new List<ResearchFinding>();

        var used = 0;
        for (var i = findings.Count - 1; i >= 0; i--)
        {
            var cost = TokenEstimator.Estimate(
                JsonSerializer.Serialize(findings[i], EnvelopeJsonOptions), budget);
            if (selected.Count > 0 && used + cost > limit)
            {
                omitted.Add(findings[i]);
                continue;
            }
            selected.Add(findings[i]);
            used += cost;
        }

        selected.Reverse();
        omitted.Reverse();
        return selected;
    }

    private static Task<string?> ReadLineAsync(CancellationToken ct)
    {
        // Console.ReadLine is synchronous; offload so cancellation can interrupt outer awaits.
        return Task.Run(() => Console.ReadLine(), ct);
    }
}
