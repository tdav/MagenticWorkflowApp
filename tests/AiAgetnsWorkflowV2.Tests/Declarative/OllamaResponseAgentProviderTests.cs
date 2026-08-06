using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class OllamaResponseAgentProviderTests
{
    static OllamaResponseAgentProvider CreateSut(params string[] agentNames)
    {
        var agents = agentNames.ToDictionary(
            n => n,
            n => (AIAgent)new StubAgent(n, "reply from " + n),
            StringComparer.OrdinalIgnoreCase);
        return new OllamaResponseAgentProvider(agents);
    }

    [Test]
    public async Task CreateConversationAsync_returns_distinct_ids()
    {
        var sut = CreateSut("A");
        var first = await sut.CreateConversationAsync(CancellationToken.None);
        var second = await sut.CreateConversationAsync(CancellationToken.None);
        first.Should().NotBe(second);
    }

    [Test]
    public async Task CreateMessageAsync_assigns_a_message_id_and_stores_the_message()
    {
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);

        var stored = await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "hi"), CancellationToken.None);

        stored.MessageId.Should().NotBeNullOrEmpty();
        var round = await sut.GetMessageAsync(conv, stored.MessageId!, CancellationToken.None);
        round.Text.Should().Be("hi");
    }

    [Test]
    public async Task InvokeAgentAsync_appends_the_reply_to_the_conversation()
    {
        var sut = CreateSut("Researcher");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "q"), CancellationToken.None);

        await foreach (var _ in sut.InvokeAgentAsync("Researcher", null, conv, [], null, CancellationToken.None)) { }

        var all = new List<ChatMessage>();
        await foreach (var m in sut.GetMessagesAsync(conv, null, null, null, false, CancellationToken.None))
        {
            all.Add(m);
        }

        all.Should().HaveCount(2);
        all[1].Role.Should().Be(ChatRole.Assistant);
        all[1].Text.Should().Be("reply from Researcher");
    }

    [Test]
    public async Task InvokeAgentAsync_tolerates_null_messages()
    {
        // The engine passes null when the YAML action has no `input:` block.
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);

        var act = async () =>
        {
            await foreach (var _ in sut.InvokeAgentAsync("A", null, conv, null!, null, CancellationToken.None)) { }
        };

        await act.Should().NotThrowAsync();
    }

    [Test]
    public async Task InvokeAgentAsync_throws_a_helpful_error_for_an_unknown_agent()
    {
        var sut = CreateSut("Known");
        var act = async () =>
        {
            await foreach (var _ in sut.InvokeAgentAsync("Missing", null, null, [], null, CancellationToken.None)) { }
        };

        await act.Should().ThrowAsync<InvalidOperationException>()
                 .WithMessage("*Missing*Known*");
    }

    [Test]
    public async Task GetMessagesAsync_honours_newestFirst_and_limit()
    {
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "one"), CancellationToken.None);
        await sut.CreateMessageAsync(conv, new ChatMessage(ChatRole.User, "two"), CancellationToken.None);

        var texts = new List<string>();
        await foreach (var m in sut.GetMessagesAsync(conv, 1, null, null, true, CancellationToken.None))
        {
            texts.Add(m.Text);
        }

        texts.Should().Equal("two");
    }

    [Test]
    public async Task GetMessagesAsync_throws_NotSupportedException_when_after_cursor_is_provided()
    {
        var sut = CreateSut("A");
        var conv = await sut.CreateConversationAsync(CancellationToken.None);

        var act = async () =>
        {
            await foreach (var _ in sut.GetMessagesAsync(conv, null, "some-cursor", null, false, CancellationToken.None))
            {
                // Iteration triggers the exception
            }
        };

        await act.Should().ThrowAsync<NotSupportedException>()
                 .WithMessage("*Cursor-based paging*");
    }
}
