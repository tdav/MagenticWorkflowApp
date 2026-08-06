using AiAgetnsWorkflowV2.Exceptions;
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

    public AgentCatalog(IOllamaChatClientFactory clientFactory, ILoggerFactory loggerFactory)
    {
        this.clientFactory = clientFactory;
        this.loggerFactory = loggerFactory;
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

            // ChatOptions live per ChatClientAgent, so temperature and output limits are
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
}
