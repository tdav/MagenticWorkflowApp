using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative.Events;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Answers the <c>RequestInfoEvent</c> the engine raises for an <c>InvokeFunctionTool</c> action —
/// without a reply via <see cref="StreamingRun.SendResponseAsync"/> the workflow hangs forever.
/// The engine does not consult <see cref="Microsoft.Agents.AI.Workflows.Declarative.ResponseAgentProvider.Functions"/>
/// for this action; it raises the request and expects the host to answer it directly (verified
/// experimentally — see docs/research-v2/06-spike-yaml-root.md §4.2).
/// </summary>
public sealed class RequestInfoHandler
{
    private readonly ILogger<RequestInfoHandler> logger;

    public RequestInfoHandler(ILogger<RequestInfoHandler> logger)
    {
        this.logger = logger;
    }

    public async Task HandleAsync(
        StreamingRun run, RequestInfoEvent request, IHostFunctionRegistry functions, CancellationToken cancellationToken)
    {
        if (!request.Request.TryGetDataAs<ExternalInputRequest>(out var data) || data is null)
        {
            // In SDK 1.13 a RequestInfoEvent is only ever raised for InvokeFunctionTool, so this
            // branch is unreached today — but WorkflowRunner routes every RequestInfoEvent here
            // without filtering by request type. A silent `return` would skip SendResponseAsync
            // and the workflow would hang forever with no diagnostic (the exact failure mode this
            // whole handler exists to avoid); throwing instead fails loudly and diagnosably.
            this.logger.LogError(
                "RequestInfoHandler received a RequestInfoEvent whose data is not ExternalInputRequest. Actual type: {TypeId}",
                request.Request.Data.TypeId);
            throw new NotSupportedException(
                $"RequestInfoHandler only supports ExternalInputRequest (InvokeFunctionTool) payloads. " +
                $"Actual request data type: {request.Request.Data.TypeId}.");
        }

        List<AIContent> results = [];
        foreach (var call in data.AgentResponse.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
        {
            results.Add(await this.InvokeAsync(call, functions, cancellationToken).ConfigureAwait(false));
        }

        var reply = new ExternalInputResponse(new ChatMessage(ChatRole.Tool, results));
        await run.SendResponseAsync(request.Request.CreateResponse(reply)).ConfigureAwait(false);
    }

    private async Task<FunctionResultContent> InvokeAsync(
        FunctionCallContent call, IHostFunctionRegistry functions, CancellationToken cancellationToken)
    {
        if (!functions.TryGet(call.Name, out var fn))
        {
            // Must not throw: an unanswered call leaves run.SendResponseAsync below unreached and
            // the workflow hangs forever with no diagnostic. Report the failure as the call's result
            // instead — the workflow keeps running and the YAML author sees it in their output.
            this.logger.LogWarning(
                "Unknown host function {FunctionName}. Known: {KnownFunctions}",
                call.Name, string.Join(", ", functions.Functions.Select(f => f.Name)));
            return new FunctionResultContent(
                call.CallId,
                $"Unknown host function '{call.Name}'. Known: {string.Join(", ", functions.Functions.Select(f => f.Name))}");
        }

        try
        {
            var value = await fn.InvokeAsync(new AIFunctionArguments(call.Arguments), cancellationToken).ConfigureAwait(false);
            return new FunctionResultContent(call.CallId, Unwrap(value));
        }
        catch (OperationCanceledException)
        {
            // A cancelled function call is not a function failure — let it propagate instead of
            // being reported back into the workflow as "Host function 'X' failed: ...".
            throw;
        }
        catch (Exception ex)
        {
            // Same reasoning as the unknown-name branch above: a function that throws must still
            // produce a FunctionResultContent, or the run never gets its response and hangs.
            this.logger.LogError(ex, "Host function {FunctionName} failed", call.Name);
            return new FunctionResultContent(call.CallId, $"Host function '{call.Name}' failed: {ex.Message}");
        }
    }

    // AIFunction.InvokeAsync returns a JsonElement, and the Power Fx interpreter rejects it outright
    // ("Unsupported variable type: JsonElement" in FormulaValueExtensions.ToFormula). Unwrap it to a
    // primitive CLR type before handing it to FunctionResultContent.
    private static object? Unwrap(object? value) => value is JsonElement element
        ? element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => element.GetRawText(),
        }
        : value;
}
