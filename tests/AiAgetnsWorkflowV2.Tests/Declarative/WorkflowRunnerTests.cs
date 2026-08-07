using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI.Workflows.Declarative.Mcp;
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
    static WorkflowRunner CreateRunner()
    {
        var loggerFactory = NullLoggerFactory.Instance;
        var catalog = new AgentCatalog(new StubChatClientFactory(), loggerFactory, Substitute.For<IMcpClientPool>());
        var functions = new EmptyHostFunctionRegistry();
        var requestHandler = new RequestInfoHandler(NullLogger<RequestInfoHandler>.Instance);
        var mcpToolHandler = new DefaultMcpToolHandler(httpClientProvider: null);
        var catalogAccessor = new AgentCatalogAccessor();

        return new WorkflowRunner(catalog, functions, requestHandler, mcpToolHandler, catalogAccessor, loggerFactory);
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
        var runner = CreateRunner();
        var result = await runner.RunAsync(DataPath("two-say.yaml"), "hi", CancellationToken.None);
        result.Should().NotBeNull();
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
}
