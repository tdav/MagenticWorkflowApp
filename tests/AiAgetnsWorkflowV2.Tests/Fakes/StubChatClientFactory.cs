using AiAgetnsWorkflowV2.Ai;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>Test double for <see cref="IOllamaChatClientFactory"/> — always returns a fresh <see cref="FakeChatClient"/>.</summary>
public sealed class StubChatClientFactory : IOllamaChatClientFactory
{
    public IChatClient Create() => new FakeChatClient();
}
