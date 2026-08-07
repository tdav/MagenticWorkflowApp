using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Observability;

/// <summary>
/// Ported from MagenticWorkflowApp.Services.AgentActivityLogger (V1, commit history up to
/// 2026-08-06) verbatim in behaviour: per-agent chunk buffering, two console rendering modes,
/// an <see cref="ActivitySource"/> span per agent turn, and <see cref="Meter"/> instruments for
/// turn count/duration. Only the telemetry source name changed (see <see cref="ActivitySource"/>
/// below) to match this project's <c>OpenTelemetry:ServiceName</c> ("AiAgetnsWorkflowV2").
/// </summary>
public sealed class AgentActivityLogger : IAgentActivityLogger
{
    private readonly ILogger<AgentActivityLogger> logger;
    private readonly IConsoleWriter console;

    private readonly ConcurrentDictionary<string, AgentTurnState> turns = new(StringComparer.Ordinal);
    private WorkflowDisplayMode mode = WorkflowDisplayMode.Sequential;

    // V1 used "MagenticWorkflowApp.Agents"; renamed to match this project's identity
    // (appsettings.json OpenTelemetry:ServiceName = "AiAgetnsWorkflowV2"). A mismatch here is a
    // silent telemetry loss: nothing throws, spans/measurements just never reach a listener
    // configured for the wrong source name.
    private static readonly ActivitySource ActivitySource = new("AiAgetnsWorkflowV2.Agents");
    private static readonly Meter Meter = new("AiAgetnsWorkflowV2.Agents");
    private static readonly Counter<long> TurnsCompleted = Meter.CreateCounter<long>("agent.turns.completed");
    private static readonly Histogram<double> TurnDurationMs = Meter.CreateHistogram<double>("agent.turn.duration.ms");

    public AgentActivityLogger(ILogger<AgentActivityLogger> logger, IConsoleWriter console)
    {
        this.logger = logger;
        this.console = console;
    }

    public void SetWorkflowMode(WorkflowDisplayMode m) => this.mode = m;

    public void OnTurnStarted(string agent, string? executorId = null)
    {
        this.SafeRun(() =>
        {
            AgentTurnState newState = new(DateTime.UtcNow);
            var state = this.turns.GetOrAdd(agent, newState);
            if (ReferenceEquals(state, newState))
            {
                state.Activity = ActivitySource.StartActivity($"agent.turn.{agent}");
                this.logger.LogInformation("Agent {Agent} turn started", agent);
                if (this.mode == WorkflowDisplayMode.Sequential)
                    this.console.WriteLineWithColor($"\n┌── {agent} ──", ConsoleColor.Cyan);
                else
                    this.console.WriteLineWithColor($"\n[{agent}] (started)", ConsoleColor.Cyan);
            }
        });
    }

    public void OnChunk(string agent, string text)
    {
        this.SafeRun(() =>
        {
            AgentTurnState newState = new(DateTime.UtcNow);
            var state = this.turns.GetOrAdd(agent, newState);
            if (ReferenceEquals(state, newState))
            {
                state.Activity = ActivitySource.StartActivity($"agent.turn.{agent}");
                this.logger.LogInformation("Agent {Agent} turn started", agent);
                if (this.mode == WorkflowDisplayMode.Sequential)
                    this.console.WriteLineWithColor($"\n┌── {agent} ──", ConsoleColor.Cyan);
                else
                    this.console.WriteLineWithColor($"\n[{agent}] (started)", ConsoleColor.Cyan);
            }

            lock (state.Lock)
            {
                state.Buffer.Append(text);
                state.ChunkCount++;
            }

            if (this.mode == WorkflowDisplayMode.Sequential)
                this.console.Write(text);
            else
                this.console.Write($"[{agent}] {text}");
        });
    }

    public void OnTurnCompleted(string agent, string? fullText = null)
    {
        this.SafeRun(() =>
        {
            this.turns.TryRemove(agent, out var state);

            var chunks = state?.ChunkCount ?? 0;
            var durationMs = state is null ? 0 : (DateTime.UtcNow - state.StartedUtc).TotalMilliseconds;
            var text = fullText ?? state?.Buffer.ToString() ?? string.Empty;

            state?.Activity?.SetTag("chunks", chunks);
            state?.Activity?.SetTag("text.length", text.Length);
            state?.Activity?.SetTag("durationMs", (long)durationMs);
            state?.Activity?.Dispose();

            TurnsCompleted.Add(1, new KeyValuePair<string, object?>("agent", agent));
            TurnDurationMs.Record(durationMs, new KeyValuePair<string, object?>("agent", agent));

            if (this.mode == WorkflowDisplayMode.Sequential)
                this.console.WriteLineWithColor($"\n└── end {agent} ──", ConsoleColor.Cyan);
            else
                this.console.WriteLineWithColor($"\n[{agent}] (completed)", ConsoleColor.Cyan);

            this.logger.LogInformation(
                "Agent {Agent} completed turn: chunks={Chunks}, durationMs={Duration:F0}, text={Text}",
                agent, chunks, durationMs, text);
        });
    }

    public void OnToolCall(string agent, string toolName, string? args = null)
    {
        this.SafeRun(() =>
        {
            this.console.WriteLineWithColor(
                $"[{agent}] → tool: {toolName}({args ?? string.Empty})",
                ConsoleColor.Magenta);
            this.logger.LogInformation(
                "Agent {Agent} called tool {Tool} with args {Args}",
                agent, toolName, args ?? string.Empty);
        });
    }

    public void OnManagerDecision(string managerName, string decision)
    {
        this.SafeRun(() =>
        {
            this.console.WriteLineWithColor(
                $"[{managerName}] DECISION: {decision}",
                ConsoleColor.Cyan);
            this.logger.LogInformation(
                "Manager {Manager} decision: {Decision}",
                managerName, decision);
        });
    }

    public void OnExecutorFailed(string executorId, Exception exception)
    {
        this.SafeRun(() =>
        {
            this.console.WriteLineWithColor($"[EXECUTOR:{executorId}] FAILED: {exception.Message}", ConsoleColor.Red);
            this.logger.LogError(exception, "Executor {Executor} failed", executorId);
            this.FlushAllPendingTurns("aborted");
        });
    }

    public void OnWorkflowError(Exception exception)
    {
        this.SafeRun(() =>
        {
            this.console.WriteLineWithColor($"[WORKFLOW] ERROR: {exception.Message}", ConsoleColor.Red);
            this.logger.LogError(exception, "Workflow error");
            this.FlushAllPendingTurns("aborted");
        });
    }

    public void OnWorkflowOutput(string output)
    {
        this.SafeRun(() =>
        {
            this.console.WriteLine(string.Empty);
            this.console.WriteLineWithColor(new string('=', 60), ConsoleColor.Green);
            this.console.WriteLineWithColor("FINAL RESULT:", ConsoleColor.Green);
            this.console.WriteLineWithColor(new string('=', 60), ConsoleColor.Green);
            this.console.WriteLine($"✅ {output}");
            this.console.WriteLineWithColor(new string('=', 60), ConsoleColor.Green);
            this.logger.LogInformation("Workflow output: {Output}", output);
        });
    }

    public void FlushAllPendingTurns(string reason)
    {
        this.SafeRun(() =>
        {
            foreach (var key in this.turns.Keys.ToList())
            {
                if (this.turns.TryRemove(key, out var state))
                {
                    state.Activity?.SetTag("aborted", true);
                    state.Activity?.SetTag("abort.reason", reason);
                    state.Activity?.SetStatus(ActivityStatusCode.Error, reason);
                    state.Activity?.Dispose();
                    this.logger.LogWarning(
                        "Pending turn for {Agent} flushed: reason={Reason}, chunks={Chunks}",
                        key, reason, state.ChunkCount);
                }
            }
        });
    }

    private void SafeRun(Action action)
    {
        try { action(); }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Activity logger failure");
        }
    }

    private sealed class AgentTurnState
    {
        public AgentTurnState(DateTime startedUtc) { this.StartedUtc = startedUtc; }
        public DateTime StartedUtc { get; }
        public StringBuilder Buffer { get; } = new();
        public int ChunkCount { get; set; }
        public object Lock { get; } = new();
        public Activity? Activity { get; set; }
    }
}
