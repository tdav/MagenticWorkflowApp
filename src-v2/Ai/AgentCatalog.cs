using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Mcp;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace AiAgetnsWorkflowV2.Ai;

/// <summary>
/// Loads agent definitions from a "workflow-X.agents.yaml" sidecar. The declarative schema
/// references agents by name only, so their definitions have to live outside the graph file.
/// </summary>
public sealed class AgentCatalog
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    private readonly IOllamaChatClientFactory clientFactory;
    private readonly ILoggerFactory loggerFactory;
    private readonly IMcpClientPool mcpClientPool;
    private readonly IHostFunctionRegistry hostFunctionRegistry;

    public AgentCatalog(
        IOllamaChatClientFactory clientFactory,
        ILoggerFactory loggerFactory,
        IMcpClientPool mcpClientPool,
        IHostFunctionRegistry hostFunctionRegistry)
    {
        this.clientFactory = clientFactory;
        this.loggerFactory = loggerFactory;
        this.mcpClientPool = mcpClientPool;
        this.hostFunctionRegistry = hostFunctionRegistry;
    }

    public async Task<AgentCatalogResult> LoadAsync(string sidecarPath, CancellationToken cancellationToken)
    {
        if (!File.Exists(sidecarPath))
        {
            throw new FileNotFoundException($"Agent sidecar not found: {sidecarPath}", sidecarPath);
        }

        var yaml = await File.ReadAllTextAsync(sidecarPath, cancellationToken).ConfigureAwait(false);
        var sidecar = Deserializer.Deserialize<AgentSidecar>(yaml)
            ?? throw new WorkflowValidationException($"Agent sidecar is empty: {sidecarPath}");

        if (sidecar.Agents.Count == 0)
        {
            throw new WorkflowValidationException($"Agent sidecar declares no agents: {sidecarPath}");
        }

        var chatClient = this.clientFactory.Create();

        // All agents share this one client in 1.13.0 (see AsAIAgent below), so a per-agent
        // "model" field can only be honored if it matches whatever the client is already
        // configured with. When the client doesn't expose ChatClientMetadata, globalModel
        // is null and every declared model logs — the field is never silently applied.
        var globalModel = chatClient.GetService<ChatClientMetadata>()?.DefaultModelId;

        var agents = new Dictionary<string, AIAgent>(StringComparer.OrdinalIgnoreCase);
        var logger = this.loggerFactory.CreateLogger<AgentCatalog>();

        // The "mcpServers" section is optional: sidecars that never reference it (every file
        // before this feature, and every file with no MCP-backed agent) skip pool registration
        // entirely and keep working exactly as before.
        var declaredServers = sidecar.McpServers ?? [];
        var declaredServerNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var server in declaredServers)
        {
            if (!declaredServerNames.Add(server.Name))
            {
                throw new WorkflowValidationException(
                    $"Duplicate MCP server name '{server.Name}' in {sidecarPath}.");
            }
        }
        if (declaredServers.Count > 0)
        {
            // Substitution happens once, here, before the pool ever sees the config — a stdio
            // "command"/"args" placeholder like ${MCP_FS_ROOT} must never reach Process.Start
            // unresolved, and a missing variable should fail with its own name, not a process
            // startup error.
            foreach (var server in declaredServers)
            {
                ApplyEnvVarSubstitution(server);
            }
            await this.mcpClientPool.RegisterServersAsync(declaredServers, cancellationToken).ConfigureAwait(false);
        }

        foreach (var definition in sidecar.Agents)
        {
            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                throw new WorkflowValidationException(
                    $"Every agent in {sidecarPath} must declare a non-empty name.");
            }

            if (agents.ContainsKey(definition.Name))
            {
                throw new WorkflowValidationException(
                    $"Duplicate agent name '{definition.Name}' in {sidecarPath}.");
            }

            if (!string.IsNullOrWhiteSpace(definition.Model) &&
                !string.Equals(
                    NormaliseModelForComparison(definition.Model),
                    NormaliseModelForComparison(globalModel),
                    StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning(
                    "Agent {AgentName} declares model {AgentModel}, but every agent shares one Ollama " +
                    "chat client configured with {GlobalModel}; per-agent model overrides are not applied " +
                    "in this version",
                    definition.Name, definition.Model, globalModel ?? "(default)");
            }

            var combinedTools = new List<AITool>();
            if (definition.McpServers is { Count: > 0 })
            {
                var undeclared = definition.McpServers.FirstOrDefault(name => !declaredServerNames.Contains(name));
                if (undeclared is not null)
                {
                    throw new WorkflowValidationException(
                        $"Agent '{definition.Name}' references MCP server '{undeclared}', which is not " +
                        $"declared in this sidecar's 'mcpServers' section: {sidecarPath}.");
                }

                var resolved = await this.mcpClientPool
                    .GetToolsAsync(definition.McpServers, cancellationToken)
                    .ConfigureAwait(false);
                combinedTools.AddRange(resolved);
            }

            // The "plugins" section binds host functions (IHostFunctionRegistry, e.g. GetCurrentTime,
            // GetWeather) straight into this agent's ChatOptions.Tools, so the model decides itself
            // whether/how many times/with what arguments to call them — as opposed to InvokeFunctionTool,
            // which hardcodes a single call with literal arguments at the graph level. A name that
            // isn't registered fails loudly here rather than leaving the agent silently toolless.
            if (definition.Plugins is { Count: > 0 })
            {
                foreach (var pluginName in definition.Plugins)
                {
                    if (!this.hostFunctionRegistry.TryGet(pluginName, out var fn))
                    {
                        var available = string.Join(", ", this.hostFunctionRegistry.Functions.Select(f => f.Name));
                        throw new WorkflowValidationException(
                            $"Agent '{definition.Name}' references plugin '{pluginName}', which is not " +
                            $"registered in IHostFunctionRegistry: {sidecarPath}. Available functions: {available}.");
                    }

                    combinedTools.Add(fn);
                }
            }

            List<AITool>? tools = combinedTools.Count > 0 ? combinedTools : null;

            // ChatOptions live per ChatClientAgent, so temperature, output limits and MCP tools are
            // honoured per agent even though every agent shares one IChatClient.
            var agentOptions = new ChatClientAgentOptions
            {
                Name = definition.Name,
                Description = definition.Description,
                ChatOptions = new ChatOptions
                {
                    Instructions = definition.Instructions,
                    Temperature = definition.Temperature,
                    MaxOutputTokens = definition.MaxOutputTokens,
                    Tools = tools,
                },
            };

            agents[definition.Name] = chatClient.AsAIAgent(agentOptions, this.loggerFactory, services: null);
        }

        logger.LogInformation("Loaded {Count} agents from {Path}", agents.Count, sidecarPath);

        return new AgentCatalogResult(agents, sidecar.ExpectedExecutorCount);
    }

    /// <summary>
    /// Strips the ":cloud" suffix Ollama Cloud model tags carry, mirroring
    /// <see cref="Configuration.OllamaOptions.NormalisedModel"/>, so a sidecar's "model:" field
    /// compares equal to the global model regardless of which side spells the suffix.
    /// </summary>
    private static string? NormaliseModelForComparison(string? model) =>
        model is not null && model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)
            ? model[..^6]
            : model;

    /// <summary>
    /// Resolves ${VAR} placeholders in-place in Command, Args, Env, Url, and Headers — every
    /// field a stdio/http transport reads. Env keys are left untouched: they are literal
    /// variable names the sidecar author chose for the child process, not values sourced from
    /// this process's environment, so only the dictionary values are substituted (matching how
    /// Headers is handled below).
    /// </summary>
    private static void ApplyEnvVarSubstitution(McpServerConfiguration server)
    {
        server.Command = server.Command is null ? null : EnvVarSubstitution.Apply(server.Command);
        server.Args = server.Args.Select(EnvVarSubstitution.Apply).ToList();
        server.Url = server.Url is null ? null : EnvVarSubstitution.Apply(server.Url);
        if (server.Env.Count > 0)
        {
            server.Env = server.Env.ToDictionary(kv => kv.Key, kv => EnvVarSubstitution.Apply(kv.Value));
        }
        if (server.Headers.Count > 0)
        {
            server.Headers = server.Headers.ToDictionary(kv => kv.Key, kv => EnvVarSubstitution.Apply(kv.Value));
        }
    }
}
