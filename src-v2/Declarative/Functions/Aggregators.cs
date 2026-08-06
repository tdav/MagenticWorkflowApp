using System.Text;
using AiAgetnsWorkflowV2.Exceptions;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative.Functions;

/// <summary>
/// Fan-in strategies for concurrent agent runs (see <see cref="ConcurrentFunction"/>) — ported
/// unchanged from <c>MagenticWorkflowApp.Services.Executors.ConcurrentWorkflowExecutor</c> (V1).
/// "Collect" is the SDK's own default behaviour, so it resolves to <see langword="null"/> rather
/// than a delegate: <c>AgentWorkflowBuilder.BuildConcurrent</c> has an aggregator-less overload.
/// </summary>
public static class Aggregators
{
    public static Func<IList<List<ChatMessage>>, List<ChatMessage>>? Resolve(string strategy) =>
        strategy.ToLowerInvariant() switch
        {
            "collect" => null,
            "merge" => Merge,
            "vote" => Vote,
            _ => throw new WorkflowValidationException(
                $"Unknown aggregation strategy '{strategy}' (supported: Collect, Merge, Vote)"),
        };

    /// <summary>Joins every participant's last answer into a single labeled message.</summary>
    public static List<ChatMessage> Merge(IList<List<ChatMessage>> results)
    {
        var sb = new StringBuilder();
        foreach (var last in LastAnswers(results))
        {
            sb.Append(last.AuthorName ?? "agent").Append(": ").AppendLine(last.Text).AppendLine();
        }

        return new List<ChatMessage> { new(ChatRole.Assistant, sb.ToString().TrimEnd()) };
    }

    /// <summary>Returns the most common answer (normalized text comparison); ties keep participant order.</summary>
    public static List<ChatMessage> Vote(IList<List<ChatMessage>> results)
    {
        var answers = LastAnswers(results);
        if (answers.Count == 0)
        {
            return new List<ChatMessage>();
        }

        var winner = answers
            .GroupBy(m => m.Text.Trim().ToLowerInvariant())
            .OrderByDescending(g => g.Count())
            .First()
            .First();
        return new List<ChatMessage> { winner };
    }

    private static List<ChatMessage> LastAnswers(IList<List<ChatMessage>> results) =>
        results
            .Select(messages => messages.LastOrDefault(m => !string.IsNullOrWhiteSpace(m.Text)))
            .Where(m => m is not null)
            .Select(m => m!)
            .ToList();
}
