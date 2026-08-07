using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AiAgetnsWorkflowV2.Declarative.Functions;

/// <summary>
/// Host-side bridge for the <c>InvokeFunctionTool</c> action <c>RunDeepResearch</c>: runs the
/// five-role Clarifier→Planner→Researcher×N→Critic→Synthesizer pipeline
/// (<see cref="DeepResearchOrchestrator"/>) for one topic and returns the final markdown report
/// as text. The declarative schema has no equivalent (iterative research/critic loop, dynamic
/// per-sub-question Researcher instances, interactive clarification), so this is what a YAML file
/// calls instead:
/// <code>
/// - kind: InvokeFunctionTool
///   functionName: RunDeepResearch
///   arguments: { topic: "=System.LastMessage.Text" }
/// </code>
/// Pipeline and role configuration is read from a dedicated sidecar file rather than the agents
/// sidecar <see cref="Ai.AgentCatalog"/> loads: AgentCatalog gives every named agent exactly one
/// shared-client instance, but Researcher needs a fresh ad-hoc instance per sub-question
/// (<see cref="DeepResearchOrchestrator.RunAsync"/>) and the four persistent roles need a
/// history-window override AgentCatalog has no field for. The sidecar format still reuses
/// <see cref="Ai.AgentDefinition"/> for each role, so this is additive to — not a fork of — the
/// existing agent-definition schema.
/// </summary>
public sealed class DeepResearchFunction
{
    /// <summary>Default sidecar path, relative to AppContext.BaseDirectory (matches the "workflows/**/*.yaml" CopyToOutputDirectory glob).</summary>
    public const string DefaultConfigPath = "workflows/deep-research.pipeline.yaml";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private readonly DeepResearchOrchestrator orchestrator;
    private readonly string configPath;
    private readonly ILogger<DeepResearchFunction> logger;

    public DeepResearchFunction(DeepResearchOrchestrator orchestrator, string configPath, ILogger<DeepResearchFunction> logger)
    {
        this.orchestrator = orchestrator;
        this.configPath = configPath;
        this.logger = logger;
    }

    /// <summary>Wraps <see cref="RunDeepResearchAsync"/> as the AIFunction registered under "RunDeepResearch".</summary>
    public AIFunction AsAIFunction() => AIFunctionFactory.Create(
        this.RunDeepResearchAsync,
        name: "RunDeepResearch",
        description: "Runs the Clarifier→Planner→Researcher×N→Critic→Synthesizer deep-research " +
                      "pipeline for the given topic and returns the final markdown report as text. " +
                      "The Clarifier's follow-up dialog only runs when the console is interactive " +
                      "(stdin not redirected/absent); a non-interactive run proceeds straight from " +
                      "the given topic instead of hanging on a read nobody will answer.");

    internal async Task<string> RunDeepResearchAsync(string topic, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            throw new WorkflowValidationException("RunDeepResearch requires a non-empty 'topic'.");
        }

        var config = await this.LoadConfigAsync(cancellationToken).ConfigureAwait(false);
        return await this.orchestrator.RunAsync(topic, config, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DeepResearchConfiguration> LoadConfigAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(this.configPath))
        {
            throw new FileNotFoundException(
                $"DeepResearch pipeline config not found: {this.configPath}", this.configPath);
        }

        var yaml = await File.ReadAllTextAsync(this.configPath, cancellationToken).ConfigureAwait(false);
        var config = Deserializer.Deserialize<DeepResearchConfiguration>(yaml)
            ?? throw new WorkflowValidationException($"DeepResearch pipeline config is empty: {this.configPath}");

        ValidateRoles(config, this.configPath);

        this.logger.LogInformation("Loaded DeepResearch pipeline config from {Path}", this.configPath);
        return config;
    }

    /// <summary>
    /// Guards against a sidecar that never declares one of the five roles: YamlDotNet silently
    /// leaves a missing mapping key as the property's default — an <see cref="AgentDefinition"/>
    /// with empty Name and Instructions — instead of failing to deserialize, so an incomplete
    /// sidecar would otherwise reach the pipeline as a silently "empty" agent.
    /// </summary>
    internal static void ValidateRoles(DeepResearchConfiguration config, string sidecarPath)
    {
        var roles = new (string RoleName, AgentDefinition Definition)[]
        {
            ("Clarifier", config.Clarifier),
            ("Planner", config.Planner),
            ("Researcher", config.Researcher),
            ("Critic", config.Critic),
            ("Synthesizer", config.Synthesizer),
        };

        foreach (var (roleName, definition) in roles)
        {
            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                throw new WorkflowValidationException(
                    $"DeepResearch role '{roleName}' in {sidecarPath} must have a non-empty name.");
            }
            if (string.IsNullOrWhiteSpace(definition.Instructions))
            {
                throw new WorkflowValidationException(
                    $"DeepResearch role '{roleName}' in {sidecarPath} must have non-empty instructions.");
            }
        }
    }
}
