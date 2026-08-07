using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

public sealed class FakeChatClient : IChatClient
{
    public IEnumerable<ChatMessage>? LastMessages { get; private set; }
    public ChatOptions? LastOptions { get; private set; }

    /// <summary>Every request received via GetResponseAsync, in order.</summary>
    public List<IReadOnlyList<ChatMessage>> Requests { get; } = new();

    public int CallCount => Requests.Count;

    /// <summary>Canned assistant reply text.</summary>
    public string ResponseText { get; set; } = "ok";

    /// <summary>
    /// When set, <see cref="GetStreamingResponseAsync"/> yields these updates instead of an empty
    /// stream. Optional and defaults to null so every existing caller keeps today's (empty-stream)
    /// behaviour unchanged.
    /// </summary>
    public IReadOnlyList<ChatResponseUpdate>? StreamingUpdates { get; set; }

    /// <summary>Returned by <see cref="GetService"/> when a caller asks for <see cref="ChatClientMetadata"/>.</summary>
    public ChatClientMetadata? Metadata { get; set; }

    /// <summary>
    /// When set, <see cref="GetStreamingResponseAsync"/> awaits <c>Task.Delay(delay, cancellationToken)</c>
    /// before yielding anything, so a token cancelled mid-call actually throws
    /// <see cref="OperationCanceledException"/> instead of the call completing first. Optional and
    /// defaults to null so every existing caller keeps today's (immediate) behaviour unchanged.
    /// </summary>
    public TimeSpan? StreamingDelay { get; set; }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var snapshot = messages.ToList();
        LastMessages = snapshot;
        LastOptions = options;
        Requests.Add(snapshot);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, ResponseText)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        LastMessages = messages;
        LastOptions = options;
        var updates = this.StreamingUpdates ?? Array.Empty<ChatResponseUpdate>();
        return ToAsync(updates, this.StreamingDelay, cancellationToken);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ToAsync(
        IReadOnlyList<ChatResponseUpdate> updates,
        TimeSpan? delay,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (delay is { } d)
        {
            await Task.Delay(d, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Task.CompletedTask;
        }

        foreach (var update in updates)
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata) ? this.Metadata : null;

    public void Dispose() { }
}
