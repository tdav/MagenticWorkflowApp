using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative.Events;
using Microsoft.Extensions.AI;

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
    public async Task HandleAsync(
        StreamingRun run, RequestInfoEvent request, IHostFunctionRegistry functions, CancellationToken cancellationToken)
    {
        if (!request.Request.TryGetDataAs<ExternalInputRequest>(out var data) || data is null)
        {
            return;
        }

        List<AIContent> results = [];
        foreach (var call in data.AgentResponse.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
        {
            results.Add(await InvokeAsync(call, functions, cancellationToken).ConfigureAwait(false));
        }

        var reply = new ExternalInputResponse(new ChatMessage(ChatRole.Tool, results));
        await run.SendResponseAsync(request.Request.CreateResponse(reply)).ConfigureAwait(false);
    }

    private static async Task<FunctionResultContent> InvokeAsync(
        FunctionCallContent call, IHostFunctionRegistry functions, CancellationToken cancellationToken)
    {
        if (!functions.TryGet(call.Name, out var fn))
        {
            // Must not throw: an unanswered call leaves run.SendResponseAsync below unreached and
            // the workflow hangs forever with no diagnostic. Report the failure as the call's result
            // instead — the workflow keeps running and the YAML author sees it in their output.
            return new FunctionResultContent(
                call.CallId,
                $"Unknown host function '{call.Name}'. Known: {string.Join(", ", functions.Functions.Select(f => f.Name))}");
        }

        try
        {
            var value = await fn.InvokeAsync(new AIFunctionArguments(call.Arguments), cancellationToken).ConfigureAwait(false);
            return new FunctionResultContent(call.CallId, Unwrap(value));
        }
        catch (Exception ex)
        {
            // Same reasoning as the unknown-name branch above: a function that throws must still
            // produce a FunctionResultContent, or the run never gets its response and hangs.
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
