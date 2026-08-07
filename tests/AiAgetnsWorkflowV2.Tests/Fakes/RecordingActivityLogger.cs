using AiAgetnsWorkflowV2.Observability;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>
/// Ported from MagenticWorkflowApp.Tests.TestDoubles.RecordingActivityLogger (V1) verbatim.
/// Used by WorkflowRunnerTests to assert which IAgentActivityLogger calls a run produced without
/// going through the real console/OpenTelemetry pipeline.
/// </summary>
public sealed class RecordingActivityLogger : IAgentActivityLogger
{
    public sealed record Call(string Method, string? Arg1 = null, string? Arg2 = null, Exception? Ex = null);

    private readonly List<Call> calls = new();
    public IReadOnlyList<Call> Calls => this.calls;

    public void SetWorkflowMode(WorkflowDisplayMode mode)
        => this.calls.Add(new Call("SetWorkflowMode", mode.ToString()));

    public void OnTurnStarted(string agent, string? executorId = null)
        => this.calls.Add(new Call("OnTurnStarted", agent, executorId));

    public void OnChunk(string agent, string text)
        => this.calls.Add(new Call("OnChunk", agent, text));

    public void OnTurnCompleted(string agent, string? fullText = null)
        => this.calls.Add(new Call("OnTurnCompleted", agent, fullText));

    public void OnToolCall(string agent, string toolName, string? args = null)
        => this.calls.Add(new Call("OnToolCall", agent, toolName + (args is null ? "" : "(" + args + ")")));

    public void OnManagerDecision(string managerName, string decision)
        => this.calls.Add(new Call("OnManagerDecision", managerName, decision));

    public void OnExecutorFailed(string executorId, Exception exception)
        => this.calls.Add(new Call("OnExecutorFailed", executorId, null, exception));

    public void OnWorkflowError(Exception exception)
        => this.calls.Add(new Call("OnWorkflowError", null, null, exception));

    public void OnWorkflowOutput(string output)
        => this.calls.Add(new Call("OnWorkflowOutput", output));

    public void FlushAllPendingTurns(string reason)
        => this.calls.Add(new Call("FlushAllPendingTurns", reason));
}
