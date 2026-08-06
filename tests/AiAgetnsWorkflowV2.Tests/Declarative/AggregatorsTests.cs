using AiAgetnsWorkflowV2.Declarative.Functions;
using AiAgetnsWorkflowV2.Exceptions;
using FluentAssertions;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class AggregatorsTests
{
    private static List<ChatMessage> Answer(string author, string text) => new()
    {
        new ChatMessage(ChatRole.User, "task"),
        new ChatMessage(ChatRole.Assistant, text) { AuthorName = author },
    };

    [Test]
    [Arguments("Collect", true)]
    [Arguments("collect", true)]
    [Arguments("Merge", false)]
    [Arguments("Vote", false)]
    public void Resolve_KnownStrategies(string strategy, bool expectNull)
    {
        var aggregator = Aggregators.Resolve(strategy);

        (aggregator is null).Should().Be(expectNull);
    }

    [Test]
    public void Resolve_UnknownStrategy_Throws()
    {
        var act = () => Aggregators.Resolve("Median");

        act.Should().Throw<WorkflowValidationException>().WithMessage("*Median*");
    }

    [Test]
    public void Merge_JoinsAllAnswersWithAuthorLabels()
    {
        var results = new List<List<ChatMessage>>
        {
            Answer("OptimistAgent", "Yes."),
            Answer("SkepticAgent", "Maybe."),
        };

        var merged = Aggregators.Merge(results);

        merged.Should().HaveCount(1);
        merged[0].Role.Should().Be(ChatRole.Assistant);
        merged[0].Text.Should().Contain("OptimistAgent: Yes.").And.Contain("SkepticAgent: Maybe.");
    }

    [Test]
    public void Vote_MajorityAnswerWins()
    {
        var results = new List<List<ChatMessage>>
        {
            Answer("A", "42"),
            Answer("B", "41"),
            Answer("C", " 42 "), // normalized comparison: whitespace/case-insensitive
        };

        var voted = Aggregators.Vote(results);

        voted.Should().HaveCount(1);
        voted[0].Text.Trim().Should().Be("42");
    }

    [Test]
    public void Vote_Tie_KeepsParticipantOrder()
    {
        var results = new List<List<ChatMessage>>
        {
            Answer("A", "first"),
            Answer("B", "second"),
        };

        Aggregators.Vote(results)[0].Text.Should().Be("first");
    }

    [Test]
    public void Vote_NoTextAnswers_ReturnsEmpty()
    {
        var results = new List<List<ChatMessage>> { new() { new ChatMessage(ChatRole.Assistant, "") } };

        Aggregators.Vote(results).Should().BeEmpty();
    }
}
