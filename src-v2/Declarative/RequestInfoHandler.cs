using Microsoft.Agents.AI.Workflows;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Answers the <c>RequestInfoEvent</c> the engine raises for an <c>InvokeFunctionTool</c> action —
/// without a reply via <see cref="StreamingRun.SendResponseAsync"/> the workflow hangs forever.
/// </summary>
/// <remarks>
/// Declared in Task 5 so <see cref="WorkflowRunner"/> can compile and be tested; the body is
/// implemented in Task 6. Deliberately not a silent no-op: leaving <c>InvokeFunctionTool</c>
/// unanswered hangs the workflow with no diagnostic, so this stub fails loudly instead.
/// </remarks>
public sealed class RequestInfoHandler
{
    public Task HandleAsync(
        StreamingRun run, RequestInfoEvent request, IHostFunctionRegistry functions, CancellationToken cancellationToken) =>
        throw new NotImplementedException(
            "RequestInfoHandler.HandleAsync is implemented in Task 6. A workflow that reaches an " +
            "InvokeFunctionTool action cannot be answered yet.");
}
