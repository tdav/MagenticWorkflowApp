using AiAgetnsWorkflowV2.Configuration;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace AiAgetnsWorkflowV2.Ai;

public interface IOllamaChatClientFactory
{
    IChatClient Create();
}

/// <summary>
/// Builds the single <see cref="IChatClient"/> every agent shares, pointed at Ollama Cloud
/// and wrapped in the context-budget middleware.
/// </summary>
public sealed class OllamaChatClientFactory : IOllamaChatClientFactory
{
    private readonly OllamaOptions options;
    private readonly ContextBudgetConfiguration budget;
    private readonly ILoggerFactory loggerFactory;

    public OllamaChatClientFactory(
        IOptions<OllamaOptions> options,
        ContextBudgetConfiguration budget,
        ILoggerFactory loggerFactory)
    {
        this.options = options.Value;
        this.budget = budget;
        this.loggerFactory = loggerFactory;
    }

    public IChatClient Create()
    {
        if (string.IsNullOrWhiteSpace(this.options.ApiKey))
        {
            throw new InvalidOperationException(
                "Ollama:ApiKey is not configured. Set it via user secrets: " +
                "dotnet user-secrets set \"Ollama:ApiKey\" \"<key>\" --project src-v2/");
        }

        // OllamaApiClient appends "api/chat" itself, so the base address is the host root.
        var ollama = new OllamaApiClient(this.options.BaseUri(), this.options.NormalisedModel());
        ollama.DefaultRequestHeaders["Authorization"] = "Bearer " + this.options.ApiKey;

        // OllamaApiClient implements IChatClient explicitly — the cast is required.
        var inner = (IChatClient)ollama;

        return new TokenTrimmingChatClient(
            inner,
            () => this.budget,
            this.loggerFactory.CreateLogger<TokenTrimmingChatClient>());
    }
}
