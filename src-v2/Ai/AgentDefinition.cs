using Microsoft.Agents.AI;

namespace AiAgetnsWorkflowV2.Ai;

/// <summary>One agent entry from a "workflow-X.agents.yaml" sidecar file.</summary>
public sealed class AgentDefinition
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Instructions { get; set; } = string.Empty;
    public string? Model { get; set; }
    public float? Temperature { get; set; }
    public int? MaxOutputTokens { get; set; }
}

/// <summary>Root of a "workflow-X.agents.yaml" sidecar file.</summary>
public sealed class AgentSidecar
{
    public int ExpectedExecutorCount { get; set; }
    public List<AgentDefinition> Agents { get; set; } = [];
}

/// <summary>Result of loading a sidecar: agents built and ready, keyed by name (case-insensitive).</summary>
public sealed record AgentCatalogResult(
    IReadOnlyDictionary<string, AIAgent> Agents,
    int ExpectedExecutorCount);
