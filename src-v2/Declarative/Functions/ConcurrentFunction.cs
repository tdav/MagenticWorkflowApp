using AiAgetnsWorkflowV2.Exceptions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative.Functions;

/// <summary>
/// Host-side bridge for the <c>InvokeFunctionTool</c> action <c>RunConcurrentAgents</c>: fans a
/// prompt out to several catalog agents in parallel and returns the aggregated text. The
/// declarative schema has no native fan-out, so this is what a YAML file calls instead:
/// <code>
/// - kind: InvokeFunctionTool
///   functionName: RunConcurrentAgents
///   arguments: { agentNames: "A,B,C", prompt: "=System.LastMessage.Text", strategy: merge }
/// </code>
/// </summary>
public sealed class ConcurrentFunction
{
    private readonly IAgentCatalogAccessor catalogAccessor;

    public ConcurrentFunction(IAgentCatalogAccessor catalogAccessor)
    {
        this.catalogAccessor = catalogAccessor;
    }

    /// <summary>Wraps <see cref="RunConcurrentAgentsAsync"/> as the AIFunction registered under "RunConcurrentAgents".</summary>
    public AIFunction AsAIFunction() => AIFunctionFactory.Create(
        this.RunConcurrentAgentsAsync,
        name: "RunConcurrentAgents",
        description: "Fans a prompt out to several catalog agents concurrently and aggregates their replies. " +
                      "strategy: collect (SDK default — every participant's last answer), merge (all answers " +
                      "joined into one message), or vote (the most common answer wins).");

    internal async Task<string> RunConcurrentAgentsAsync(
        string agentNames, string prompt, string strategy, CancellationToken cancellationToken = default)
    {
        var names = agentNames.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            throw new WorkflowValidationException(
                "RunConcurrentAgents requires at least one agent name in 'agentNames'.");
        }

        var catalog = this.catalogAccessor.Current;
        var participants = new List<AIAgent>(names.Length);
        foreach (var name in names)
        {
            if (!catalog.TryGetValue(name, out var agent))
            {
                throw new WorkflowValidationException(
                    $"RunConcurrentAgents references unknown agent '{name}'. Known: {string.Join(", ", catalog.Keys)}");
            }

            participants.Add(agent);
        }

        var aggregator = Aggregators.Resolve(strategy);
        var workflow = aggregator is null
            ? AgentWorkflowBuilder.BuildConcurrent(participants)
            : AgentWorkflowBuilder.BuildConcurrent(participants, aggregator);

        await using var run = await InProcessExecution
            .RunStreamingAsync(workflow, prompt, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // SDK 1.13: agent executors (ChatProtocolExecutor) buffer incoming messages and only take
        // their turn on receiving a TurnToken — without it the run halts instantly having executed
        // nothing. Same fix as MagenticWorkflowApp.Services.Executors.AgentTeamBuilder.RunWorkflowAsync
        // (V1, commit f5a8030); AgentWorkflowBuilder.BuildConcurrent uses the same executor type.
        // TrySendMessageAsync has no CancellationToken overload in SDK 1.13.
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true)).ConfigureAwait(false);

        List<ChatMessage>? output = null;
        var errors = new List<Exception>();
        await foreach (var evt in run.WatchStreamAsync(cancellationToken).ConfigureAwait(false))
        {
            switch (evt)
            {
                case WorkflowOutputEvent o when o.Data is List<ChatMessage> messages:
                    output = messages;
                    break;

                // Concurrent fan-out (AgentWorkflowBuilder.BuildConcurrent) has no InvokeFunctionTool
                // actions and no Magentic plan-review step, so nothing here should ever raise a
                // RequestInfoEvent. This is the only one of the three event loops in this project
                // (WorkflowRunner, MagenticFunction, this one) that used to leave it unhandled — a
                // request would fall through the switch, WatchStreamAsync would never see the
                // RequestHaltEvent it needs to end, and the run would hang forever with no error.
                // Fail loudly instead: see MagenticFunction.HandleRequestAsync for the same reasoning.
                case RequestInfoEvent request:
                    throw new NotSupportedException(
                        $"RunConcurrentAgents received an unexpected external request (type: " +
                        $"{request.Request.Data.TypeId}). Concurrent fan-out has no request-handling " +
                        "path configured for it.");

                case ExecutorFailedEvent failed:
                    errors.Add(failed.Data as Exception
                        ?? new InvalidOperationException($"Executor '{failed.ExecutorId}' failed"));
                    break;

                case WorkflowErrorEvent error:
                    errors.Add(error.Exception ?? new InvalidOperationException("Unknown workflow error"));
                    break;
            }
        }

        // StreamingRun.WatchStreamAsync(CancellationToken) (SDK 1.13.0 XML docs): "If cancellation
        // is requested, the stream will end and no further events will be yielded, but this will
        // not cancel the workflow execution." The foreach above therefore ends silently on
        // cancellation instead of throwing — recheck the token here so a cancelled run surfaces as
        // OperationCanceledException instead of returning as if it had completed normally.
        cancellationToken.ThrowIfCancellationRequested();

        if (errors.Count > 0)
        {
            throw errors.Count == 1
                ? new InvalidOperationException("RunConcurrentAgents failed", errors[0])
                : new AggregateException("RunConcurrentAgents failed with multiple errors", errors);
        }

        if (output is null)
        {
            return string.Empty;
        }

        return string.Join(
            Environment.NewLine,
            output.Where(m => !string.IsNullOrWhiteSpace(m.Text))
                  .Select(m => $"{m.AuthorName ?? m.Role.Value}: {m.Text}"));
    }
}
