using AiAgetnsWorkflowV2.Exceptions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Specialized.Magentic;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Declarative.Functions;

/// <summary>
/// Host-side bridge for the <c>InvokeFunctionTool</c> action <c>RunMagentic</c>: runs an LLM-managed
/// Magentic-One orchestration (planning, progress ledger, dynamic next-speaker selection) over
/// catalog agents and returns the final answer as text. Magentic orchestration has no declarative-
/// schema equivalent, so this is what a YAML file calls instead:
/// <code>
/// - kind: InvokeFunctionTool
///   functionName: RunMagentic
///   arguments: { managerAgent: "Manager", participantAgents: "Researcher,Coder", task: "...",
///                maxRounds: 10, maxStalls: 3, maxResets: 2, requirePlanSignoff: false }
/// </code>
/// Mirrors <see cref="ConcurrentFunction"/> (Task 6): same catalog access, same TurnToken +
/// WatchStreamAsync execution pattern, same "await using run" disposal.
/// </summary>
public sealed class MagenticFunction
{
    // A prior V1 spec (docs/superpowers/specs/2026-05-04-magentic-activity-logging-design.md §Risks)
    // found the manager's raw plan text noisy enough in logs to warrant a cap; same ceiling here.
    private const int PlanLogCharLimit = 1000;

    private readonly IAgentCatalogAccessor catalogAccessor;
    private readonly ILogger<MagenticFunction> logger;

    public MagenticFunction(IAgentCatalogAccessor catalogAccessor, ILogger<MagenticFunction> logger)
    {
        this.catalogAccessor = catalogAccessor;
        this.logger = logger;
    }

    /// <summary>Wraps <see cref="RunMagenticAsync"/> as the AIFunction registered under "RunMagentic".</summary>
    public AIFunction AsAIFunction() => AIFunctionFactory.Create(
        this.RunMagenticAsync,
        name: "RunMagentic",
        description: "Runs an LLM-managed Magentic-One orchestration: a manager agent plans, tracks " +
                      "progress and picks the next speaker among the given participant agents until " +
                      "the task is done or a limit is hit. Returns the final answer as text. The " +
                      "manager model must reliably return valid JSON (e.g. glm-5.2) — models without " +
                      "that (e.g. gpt-oss) cause repeated stall/replan cycles instead of progress. " +
                      "requirePlanSignoff does not block execution: there is no human reviewer in this " +
                      "host function, so every plan is approved automatically without human involvement; " +
                      "the flag only controls whether a plan review step is raised and the plan logged.");

    internal async Task<string> RunMagenticAsync(
        string managerAgent, string participantAgents, string task,
        int maxRounds, int maxStalls, int maxResets, bool requirePlanSignoff,
        CancellationToken cancellationToken = default)
    {
        var workflow = this.BuildWorkflow(
            managerAgent, participantAgents, maxRounds, maxStalls, maxResets, requirePlanSignoff);

        await using var run = await InProcessExecution
            .RunStreamingAsync(workflow, task, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // SDK 1.13: agent executors (ChatProtocolExecutor) buffer incoming messages and only take
        // their turn on receiving a TurnToken — without it the run halts instantly having executed
        // nothing. Same fix as ConcurrentFunction / MagenticWorkflowApp.Services.Executors.AgentTeamBuilder
        // (V1, commit f5a8030). TrySendMessageAsync has no CancellationToken overload in SDK 1.13.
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

                case RequestInfoEvent request:
                    await this.HandleRequestAsync(run, request, cancellationToken).ConfigureAwait(false);
                    break;

                case MagenticPlanCreatedEvent plan:
                    this.logger.LogInformation(
                        "RunMagentic plan created: {Plan}", Truncate(plan.FullTaskLedger.Text));
                    break;

                case MagenticReplannedEvent replan:
                    this.logger.LogInformation(
                        "RunMagentic replanned after a stall: {Plan}", Truncate(replan.FullTaskLedger.Text));
                    break;

                case MagenticProgressLedgerUpdatedEvent ledger:
                    this.logger.LogInformation(
                        "RunMagentic progress ledger: satisfied={IsRequestSatisfied} inLoop={IsInLoop} " +
                        "progressing={IsProgressBeingMade} nextSpeaker={NextSpeaker}",
                        ledger.ProgressLedger.IsRequestSatisfied,
                        ledger.ProgressLedger.IsInLoop,
                        ledger.ProgressLedger.IsProgressBeingMade,
                        ledger.ProgressLedger.NextSpeaker);
                    break;

                // Catch-all for any future MagenticOrchestratorEvent subtype the SDK adds beyond the
                // three above — logged rather than silently dropped.
                case MagenticOrchestratorEvent other:
                    this.logger.LogDebug("RunMagentic orchestrator event: {EventType}", other.GetType().Name);
                    break;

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
                ? new InvalidOperationException("RunMagentic failed", errors[0])
                : new AggregateException("RunMagentic failed with multiple errors", errors);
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

    /// <summary>
    /// Answers a plan-review request raised when <c>requirePlanSignoff</c> is <see langword="true"/>.
    /// There is no human on the other end of a host function, so every plan is approved as-is —
    /// the alternative is the run hanging forever waiting for a review nobody can give. Verified
    /// experimentally (see task-7-report.md): this is the only <see cref="RequestInfoEvent"/> payload
    /// type a plain (non-declarative) Magentic run raises.
    /// </summary>
    private async Task HandleRequestAsync(StreamingRun run, RequestInfoEvent request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.Request.TryGetDataAs<MagenticPlanReviewRequest>(out var review) || review is null)
        {
            this.logger.LogError(
                "RunMagentic received an unsupported external request. Actual request data type: {TypeId}",
                request.Request.Data.TypeId);
            throw new NotSupportedException(
                $"RunMagentic received an unsupported external request. Actual request data type: " +
                $"{request.Request.Data.TypeId}.");
        }

        // review.Plan is the ChatMessage the manager proposed (MagenticPlanReviewRequest ctor param
        // "Plan" — confirmed via XML docs on microsoft.agents.ai.workflows 1.13.0, since
        // MagenticWorkflowBuilder doc comments don't cover this type). Logged here rather than left
        // to MagenticPlanCreatedEvent alone so the auto-approval decision and the plan it was made
        // against sit next to each other in the log.
        this.logger.LogInformation(
            "RunMagentic plan review request (stalled={IsStalled}): {Plan}",
            review.IsStalled, Truncate(review.Plan.Text));
        this.logger.LogInformation(
            "RunMagentic auto-approved the plan above — no human reviewer exists in this host function; " +
            "requirePlanSignoff only controls whether this review step happens at all.");
        await run.SendResponseAsync(request.Request.CreateResponse(review.Approve())).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates arguments, resolves manager + participants from the active catalog, and builds the
    /// Magentic <see cref="Workflow"/> — everything <see cref="RunMagenticAsync"/> does short of
    /// actually running it. Split out so tests can exercise validation and participant ordering
    /// without a live model: <see cref="MagenticWorkflowBuilder"/> exposes no way to inspect which
    /// agents were added, but on the built <see cref="Workflow"/>, <see cref="Workflow.ReflectExecutors"/>
    /// does — its keys are "{AgentName}_{guid}" in <c>AddParticipants</c> call order (verified
    /// experimentally, see task-7-report.md).
    /// </summary>
    internal Workflow BuildWorkflow(
        string managerAgent, string participantAgents,
        int maxRounds, int maxStalls, int maxResets, bool requirePlanSignoff)
    {
        if (maxRounds <= 0)
        {
            throw new WorkflowValidationException($"RunMagentic requires maxRounds > 0, got {maxRounds}.");
        }

        if (maxStalls < 0)
        {
            throw new WorkflowValidationException($"RunMagentic requires maxStalls >= 0, got {maxStalls}.");
        }

        if (maxResets < 0)
        {
            throw new WorkflowValidationException($"RunMagentic requires maxResets >= 0, got {maxResets}.");
        }

        var catalog = this.catalogAccessor.Current;
        var manager = ResolveAgent(managerAgent, catalog, "managerAgent");
        var participants = ResolveParticipants(participantAgents, catalog);

        return AgentWorkflowBuilder.CreateMagenticBuilderWith(manager)
            .AddParticipants(participants)
            .WithMaxRounds(maxRounds)
            .WithMaxStalls(maxStalls)
            .WithMaxResets(maxResets)
            .RequirePlanSignoff(requirePlanSignoff)
            .Build();
    }

    private static AIAgent ResolveAgent(string name, IReadOnlyDictionary<string, AIAgent> catalog, string paramName)
    {
        if (!catalog.TryGetValue(name, out var agent))
        {
            throw new WorkflowValidationException(
                $"RunMagentic references unknown agent '{name}' in '{paramName}'. Known: {string.Join(", ", catalog.Keys)}");
        }

        return agent;
    }

    /// <summary>Resolves comma-separated agent names against <paramref name="catalog"/>, preserving input order.</summary>
    private static List<AIAgent> ResolveParticipants(string participantAgents, IReadOnlyDictionary<string, AIAgent> catalog)
    {
        var names = participantAgents.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length == 0)
        {
            throw new WorkflowValidationException(
                "RunMagentic requires at least one agent name in 'participantAgents'.");
        }

        var participants = new List<AIAgent>(names.Length);
        foreach (var name in names)
        {
            participants.Add(ResolveAgent(name, catalog, "participantAgents"));
        }

        return participants;
    }

    private static string Truncate(string text) =>
        text.Length <= PlanLogCharLimit ? text : text[..PlanLogCharLimit] + "…";
}
