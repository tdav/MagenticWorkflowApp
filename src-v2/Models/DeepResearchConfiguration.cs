using AiAgetnsWorkflowV2.Ai;

namespace AiAgetnsWorkflowV2.Models;

/// <summary>
/// DeepResearch pipeline configuration. Defines five role agents
/// (Clarifier → Planner → N×Researcher → Critic → Synthesizer)
/// and pipeline-level controls. Deserialized from the sidecar
/// "workflows/deep-research.pipeline.yaml" by DeepResearchFunction.
/// </summary>
/// <remarks>
/// V1 (MagenticWorkflowApp.Models.DeepResearchConfiguration) typed the five roles as
/// AgentConfiguration, built via IAgentFactory. Neither type exists in V2 — agents here are
/// built directly from an IChatClient (see DeepResearchOrchestrator), the same way
/// AgentCatalog builds catalog agents — so each role reuses AgentDefinition (Ai namespace)
/// instead of a new near-duplicate type.
/// </remarks>
public sealed class DeepResearchConfiguration
{
    public AgentDefinition Clarifier { get; set; } = new();
    public AgentDefinition Planner { get; set; } = new();
    public AgentDefinition Researcher { get; set; } = new();
    public AgentDefinition Critic { get; set; } = new();
    public AgentDefinition Synthesizer { get; set; } = new();

    public int MaxResearchIterations { get; set; } = 2;
    public int ChatReducerWindow { get; set; } = 10;
    public int MaxParallelResearchers { get; set; } = 4;
    public int MaxClarifierTurns { get; set; } = 5;

    public string SessionsDir { get; set; } = "./sessions";
    public string ReportsDir { get; set; } = "./reports";

    /// <summary>If set, attempt to resume a prior session by id.</summary>
    public string? ResumeSessionId { get; set; }
}
