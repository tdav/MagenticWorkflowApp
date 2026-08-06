using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Drives a real declarative graph through <c>InvokeFunctionTool</c> — <see cref="StreamingRun"/>
/// is sealed with no public constructor, so there is no way to fake it; a live run is the only way
/// to observe that <see cref="RequestInfoHandler.HandleAsync"/> actually unblocks the workflow.
/// </summary>
public class RequestInfoHandlerTests
{
    private static string DataPath(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private static async Task<(string FinalText, int RequestInfoEventCount)> RunAsync(IHostFunctionRegistry functions)
    {
        var handler = new RequestInfoHandler();
        var options = new DeclarativeWorkflowOptions(new OllamaResponseAgentProvider(new Dictionary<string, AIAgent>()));

        using var reader = new StreamReader(DataPath("invoke-function.yaml"));
        var workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);

        // Safety net: if HandleAsync ever regresses to not answering, the workflow hangs forever —
        // this bounds the test instead of the test run hanging with it.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await using var run = await InProcessExecution.RunStreamingAsync(workflow, "hi").ConfigureAwait(false);

        var requestInfoEventCount = 0;
        var finalText = string.Empty;
        await foreach (var evt in run.WatchStreamAsync(cts.Token).ConfigureAwait(false))
        {
            switch (evt)
            {
                case RequestInfoEvent request:
                    requestInfoEventCount++;
                    await handler.HandleAsync(run, request, functions, cts.Token).ConfigureAwait(false);
                    break;

                case MessageActivityEvent activity:
                    finalText = activity.Data?.ToString() ?? string.Empty;
                    break;
            }
        }

        return (finalText, requestInfoEventCount);
    }

    [Test]
    public async Task HandleAsync_unwraps_JsonElement_result_and_answers_exactly_once()
    {
        // AIFunctionFactory JSON-serializes the return value, so InvokeAsync hands HandleAsync a
        // JsonElement exactly as the real engine does — this exercises Unwrap for real, not a mock.
        var echo = AIFunctionFactory.Create((string text) => "ECHO:" + text, name: "TestFunction");
        var functions = new HostFunctionRegistry(new[] { echo });

        var (finalText, requestInfoEventCount) = await RunAsync(functions);

        finalText.Should().Be("Result: ECHO:hi");
        // Exactly one RequestInfoEvent reaching the loop, each answered by exactly one HandleAsync
        // call, is what proves SendResponseAsync — internal to HandleAsync — ran exactly once: the
        // workflow could not have produced its SendActivity output otherwise.
        requestInfoEventCount.Should().Be(1);
    }

    [Test]
    public async Task HandleAsync_unknown_function_name_answers_with_error_text_not_an_exception()
    {
        var functions = new EmptyHostFunctionRegistry();

        var (finalText, requestInfoEventCount) = await RunAsync(functions);

        finalText.Should().Contain("Unknown host function").And.Contain("TestFunction");
        requestInfoEventCount.Should().Be(1);
    }
}
