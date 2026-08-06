using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class WorkflowRunnerTests
{
    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    // expectedExecutorCount documents what the matching sidecar (two-say.agents.yaml /
    // garbage-root.agents.yaml) declares — WorkflowRunner reads ExpectedExecutorCount from
    // that sidecar itself, via the same yamlPath -> ".agents.yaml" convention used in
    // production, not from this parameter.
    static WorkflowRunner CreateRunner(int expectedExecutorCount)
    {
        _ = expectedExecutorCount;

        var loggerFactory = NullLoggerFactory.Instance;
        var catalog = new AgentCatalog(new StubChatClientFactory(), loggerFactory);
        var functions = new EmptyHostFunctionRegistry();
        var requestHandler = new RequestInfoHandler();

        return new WorkflowRunner(catalog, functions, requestHandler, loggerFactory);
    }

    [Test]
    public async Task RunAsync_throws_when_the_graph_degenerates()
    {
        // A garbage root key builds a single-executor graph without any exception —
        // this is the engine's silent-failure mode and the check must catch it.
        var runner = CreateRunner(expectedExecutorCount: 4);
        var act = async () => await runner.RunAsync(DataPath("garbage-root.yaml"), "hi", CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowSchemaException>()
                 .WithMessage("*expected 4*got 1*");
    }

    [Test]
    public async Task RunAsync_accepts_a_graph_with_the_expected_executor_count()
    {
        var runner = CreateRunner(expectedExecutorCount: 4);
        var result = await runner.RunAsync(DataPath("two-say.yaml"), "hi", CancellationToken.None);
        result.Should().NotBeNull();
    }
}
