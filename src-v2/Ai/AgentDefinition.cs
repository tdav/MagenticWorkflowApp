using AiAgetnsWorkflowV2.Mcp;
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

    /// <summary>Names of servers declared in the sidecar's top-level "mcpServers" section this agent should get tools from.</summary>
    public List<string>? McpServers { get; set; }

    /// <summary>Names of host functions (as registered in <c>IHostFunctionRegistry</c>) this agent should get bound to its own <see cref="Microsoft.Extensions.AI.ChatOptions.Tools"/>, letting the model decide when and how to call them.</summary>
    public List<string>? Plugins { get; set; }
}

/// <summary>Root of a "workflow-X.agents.yaml" sidecar file.</summary>
public sealed class AgentSidecar
{
    public int ExpectedExecutorCount { get; set; }
    public List<AgentDefinition> Agents { get; set; } = [];

    /// <summary>Optional: MCP servers agents can reference by name. Absent for sidecars with no MCP-backed agents.</summary>
    public List<McpServerConfiguration>? McpServers { get; set; }
}

/// <summary>Result of loading a sidecar: agents built and ready, keyed by name (case-insensitive).</summary>
public sealed record AgentCatalogResult(
    IReadOnlyDictionary<string, AIAgent> Agents,
    int ExpectedExecutorCount);
