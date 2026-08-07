using System.Globalization;
using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Observability;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI.Workflows.Declarative.Mcp;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class WorkflowRunnerTests
{
    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    // The expected executor count is not a parameter here: WorkflowRunner reads
    // ExpectedExecutorCount from the matching sidecar (two-say.agents.yaml /
    // garbage-root.agents.yaml / no-count.agents.yaml) via the same yamlPath ->
    // ".agents.yaml" convention used in production.
    static WorkflowRunner CreateRunner(
        IAgentActivityLogger? activityLogger = null,
        IReadOnlyList<ChatResponseUpdate>? streamingUpdates = null,
        TimeSpan? streamingDelay = null)
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var functions = new EmptyHostFunctionRegistry();
        var catalog = new AgentCatalog(
            new StubChatClientFactory(streamingUpdates: streamingUpdates, streamingDelay: streamingDelay),
            loggerFactory, Substitute.For<IMcpClientPool>(), functions);
        var requestHandler = new RequestInfoHandler(NullLogger<RequestInfoHandler>.Instance);
        var mcpToolHandler = new DefaultMcpToolHandler(httpClientProvider: null);
        var catalogAccessor = new AgentCatalogAccessor();

        return new WorkflowRunner(
            catalog, functions, requestHandler, mcpToolHandler, catalogAccessor,
            activityLogger ?? new RecordingActivityLogger(), loggerFactory);
    }

    [Test]
    public async Task RunAsync_throws_when_the_graph_degenerates()
    {
        // A garbage root key builds a single-executor graph without any exception —
        // this is the engine's silent-failure mode and the check must catch it.
        var runner = CreateRunner();
        var act = async () => await runner.RunAsync(DataPath("garbage-root.yaml"), "hi", CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowSchemaException>()
                 .WithMessage("*expected 4*got 1*");
    }

    [Test]
    public async Task RunAsync_accepts_a_graph_with_the_expected_executor_count()
    {
        // two-say.yaml ends in two SendActivity actions ("First" then "Second") and no
        // WorkflowOutputEvent at all — this is the regression guard for the bug where RunAsync
        // only ever set lastOutput from WorkflowOutputEvent, so every SendActivity-terminated
        // workflow (all eleven converted ones) returned an empty string. The last SendActivity
        // to fire must win.
        var runner = CreateRunner();
        var result = await runner.RunAsync(DataPath("two-say.yaml"), "hi", CancellationToken.None);
        result.Should().Be("Second");
    }

    [Test]
    public async Task RunAsync_throws_when_sidecar_omits_expectedExecutorCount()
    {
        // A sidecar without expectedExecutorCount must fail loudly — see WorkflowRunner.VerifyShape.
        var runner = CreateRunner();
        var act = async () => await runner.RunAsync(DataPath("no-count.yaml"), "hi", CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowSchemaException>()
                 .WithMessage("*expectedExecutorCount*");
    }

    [Test]
    public async Task RunAsync_routes_SendActivity_text_through_the_activity_logger()
    {
        // two-say.yaml is two SendActivity actions and no agent invocation (see its .agents.yaml) —
        // it exercises the MessageActivityEvent -> OnWorkflowOutput mapping without depending on
        // FakeChatClient's (empty) streaming behaviour. This is the regression guard for Task 10:
        // WorkflowRunner must no longer Console.Write SendActivity text directly.
        var activityLogger = new RecordingActivityLogger();
        var runner = CreateRunner(activityLogger);

        await runner.RunAsync(DataPath("two-say.yaml"), "hi", CancellationToken.None);

        activityLogger.Calls.Should().Contain(c => c.Method == "SetWorkflowMode" && c.Arg1 == "Sequential");
        var outputs = activityLogger.Calls.Where(c => c.Method == "OnWorkflowOutput").ToList();
        outputs.Should().HaveCount(2);
        outputs.Should().Contain(c => c.Arg1 == "First");
        outputs.Should().Contain(c => c.Arg1 == "Second");
    }

    [Test]
    public async Task RunAsync_routes_agent_streaming_chunks_through_OnChunk_not_OnWorkflowOutput()
    {
        // AgentResponseUpdateEvent/AgentResponseEvent both derive from WorkflowOutputEvent, so the
        // switch in WorkflowRunner.RunAsync must match them BEFORE the generic WorkflowOutputEvent
        // case, or every streamed chunk is silently swallowed into lastOutput instead of reaching
        // the activity logger. invoke-agent.yaml exercises a real InvokeAzureAgent action; the
        // agent (EchoAgent, backed by FakeChatClient via StubChatClientFactory) streams a non-empty
        // canned reply, so this test only goes green if OnChunk actually fires.
        var updates = new[] { new ChatResponseUpdate(ChatRole.Assistant, "Hello from EchoAgent") };
        var activityLogger = new RecordingActivityLogger();
        var runner = CreateRunner(activityLogger, streamingUpdates: updates);

        await runner.RunAsync(DataPath("invoke-agent.yaml"), "hi", CancellationToken.None);

        activityLogger.Calls.Should().Contain(c => c.Method == "OnChunk" && c.Arg2 == "Hello from EchoAgent");
    }

    [Test]
    public async Task RunAsync_surfaces_cancellation_instead_of_returning_an_empty_result()
    {
        // StreamingRun.WatchStreamAsync(CancellationToken) (SDK 1.13.0 XML docs): "If cancellation is
        // requested, the stream will end and no further events will be yielded, but this will not
        // cancel the workflow execution." The await foreach in RunAsync therefore ends silently on
        // cancellation instead of throwing, so without RunAsync's own ThrowIfCancellationRequested
        // check this test would observe an empty string, not an exception — exactly like a cancelled
        // Ctrl+C run looking like a successful empty one. invoke-agent.yaml invokes EchoAgent (backed
        // by FakeChatClient), whose streaming call is held open via StreamingDelay so the token has
        // time to fire mid-call rather than the call completing first.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        var runner = CreateRunner(streamingDelay: TimeSpan.FromSeconds(30));
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        var runTask = runner.RunAsync(DataPath("invoke-agent.yaml"), "hi", cts.Token);

        // Safety timeout: a regression here (cancellation not propagating) must fail this test
        // instead of hanging the whole suite.
        using var safetyNet = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var completed = await Task.WhenAny(runTask, Task.Delay(Timeout.Infinite, safetyNet.Token));
        completed.Should().Be(runTask, "a cancelled run must not hang");

        var act = async () => await runTask;
        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
