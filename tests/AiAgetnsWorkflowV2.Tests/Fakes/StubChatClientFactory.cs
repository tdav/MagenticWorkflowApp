using AiAgetnsWorkflowV2.Ai;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>Test double for <see cref="IOllamaChatClientFactory"/> — always returns a fresh <see cref="FakeChatClient"/>.</summary>
public sealed class StubChatClientFactory : IOllamaChatClientFactory
{
    private readonly string? globalModelId;

    /// <param name="globalModelId">
    /// When set, the returned <see cref="FakeChatClient"/> exposes a <see cref="ChatClientMetadata"/>
    /// with this as <see cref="ChatClientMetadata.DefaultModelId"/>, mirroring how the real Ollama
    /// client reports its configured model.
    /// </param>
    public StubChatClientFactory(string? globalModelId = null)
    {
        this.globalModelId = globalModelId;
    }

    /// <summary>The client handed back by the most recent <see cref="Create"/> call, for post-hoc inspection.</summary>
    public FakeChatClient? LastClient { get; private set; }

    /// <summary>The <c>historyWindowOverride</c> passed to the most recent <see cref="Create"/> call.</summary>
    public int? LastHistoryWindowOverride { get; private set; }

    public IChatClient Create(int? historyWindowOverride = null)
    {
        var client = new FakeChatClient
        {
            Metadata = this.globalModelId is null
                ? null
                : new ChatClientMetadata("Ollama", new Uri("https://ollama.com"), this.globalModelId),
        };
        this.LastClient = client;
        this.LastHistoryWindowOverride = historyWindowOverride;
        return client;
    }
}
