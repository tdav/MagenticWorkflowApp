using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Feeds locally built <see cref="AIAgent"/> instances to the declarative engine.
/// The base contract is shaped around the OpenAI Responses API, so the conversation
/// store is emulated in memory here.
/// </summary>
public sealed class OllamaResponseAgentProvider : ResponseAgentProvider
{
    private readonly IReadOnlyDictionary<string, AIAgent> agents;
    private readonly ConcurrentDictionary<string, List<ChatMessage>> store = new(StringComparer.Ordinal);
    private int counter;

    public OllamaResponseAgentProvider(IReadOnlyDictionary<string, AIAgent> agents) => this.agents = agents;

    public override Task<string> CreateConversationAsync(CancellationToken cancellationToken)
    {
        var id = "conv-" + Interlocked.Increment(ref this.counter);
        this.store[id] = [];
        return Task.FromResult(id);
    }

    public override Task<ChatMessage> CreateMessageAsync(
        string conversationId, ChatMessage conversationMessage, CancellationToken cancellationToken)
    {
        conversationMessage.MessageId ??= Guid.NewGuid().ToString("N");
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            bucket.Add(conversationMessage);
        }

        return Task.FromResult(conversationMessage);
    }

    public override Task<ChatMessage> GetMessageAsync(
        string conversationId, string messageId, CancellationToken cancellationToken)
    {
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            var found = bucket.FirstOrDefault(m => m.MessageId == messageId)
                ?? throw new InvalidOperationException(
                    $"Message '{messageId}' not found in conversation '{conversationId}'.");
            return Task.FromResult(found);
        }
    }

    public override async IAsyncEnumerable<AgentResponseUpdate> InvokeAgentAsync(
        string agentId,
        string? agentVersion,
        string? conversationId,
        // Nullable: the base contract annotates this parameter as nullable, and the engine
        // really does pass null when the YAML action has no `input:` block. Declaring it
        // non-nullable here produces CS8765.
        IEnumerable<ChatMessage>? messages,
        IDictionary<string, object?>? inputArguments,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!this.agents.TryGetValue(agentId, out var agent))
        {
            throw new InvalidOperationException(
                $"Unknown agent '{agentId}'. Known agents: {string.Join(", ", this.agents.Keys)}.");
        }

        var history = new List<ChatMessage>();
        if (conversationId is not null)
        {
            var bucket = this.Bucket(conversationId);
            lock (bucket)
            {
                history.AddRange(bucket);
            }
        }

        // `messages` is null when the YAML action carries no `input:` block.
        foreach (var message in messages ?? [])
        {
            if (!history.Contains(message))
            {
                history.Add(message);
            }
        }

        List<AgentResponseUpdate> collected = [];
        await foreach (var update in agent
            .RunStreamingAsync(history, cancellationToken: cancellationToken)
            .ConfigureAwait(false))
        {
            update.AuthorName ??= agentId;
            collected.Add(update);
            yield return update;
        }

        if (conversationId is not null && collected.Count > 0)
        {
            var text = string.Concat(collected.Select(u => u.Text));
            var reply = new ChatMessage(ChatRole.Assistant, text)
            {
                AuthorName = agentId,
                MessageId = Guid.NewGuid().ToString("N"),
            };

            var bucket = this.Bucket(conversationId);
            lock (bucket)
            {
                bucket.Add(reply);
            }
        }
    }

    public override async IAsyncEnumerable<ChatMessage> GetMessagesAsync(
        string conversationId,
        int? limit,
        string? after,
        string? before,
        bool newestFirst,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (after is not null || before is not null)
        {
            throw new NotSupportedException(
                "Cursor-based paging (after/before) is not implemented: the declarative engine " +
                "does not use it in the supported scenarios.");
        }

        List<ChatMessage> snapshot;
        var bucket = this.Bucket(conversationId);
        lock (bucket)
        {
            snapshot = [.. bucket];
        }

        IEnumerable<ChatMessage> sequence = snapshot;
        if (newestFirst)
        {
            sequence = sequence.Reverse();
        }

        if (limit is > 0)
        {
            sequence = sequence.Take(limit.Value);
        }

        foreach (var message in sequence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return message;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    private List<ChatMessage> Bucket(string conversationId) =>
        this.store.GetOrAdd(conversationId, _ => []);
}
