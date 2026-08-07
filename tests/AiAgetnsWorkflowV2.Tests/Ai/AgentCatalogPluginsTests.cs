using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Ai;

/// <summary>
/// Task 11b: an agent binds host functions (e.g. GetCurrentTime, GetWeather) straight to its own
/// ChatOptions.Tools by referencing their <see cref="IHostFunctionRegistry"/> name in the sidecar's
/// "plugins" section — the model decides itself whether/how many times/with what arguments to call
/// them, unlike InvokeFunctionTool which hardcodes a single call with literal graph-level arguments.
/// </summary>
public class AgentCatalogPluginsTests
{
    private const string EnvVarName = "AIAGENTS_TEST_PLUGINS_MCP_ROOT";

    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    static IHostFunctionRegistry RegistryWithTestFunction() =>
        new HostFunctionRegistry(new[] { AIFunctionFactory.Create(() => "ok", name: "TestFunction") });

    [Test]
    public async Task LoadAsync_agent_with_registered_plugin_gets_it_in_chat_options_tools()
    {
        var factory = new StubChatClientFactory();
        var catalog = new AgentCatalog(
            factory, NullLoggerFactory.Instance, Substitute.For<IMcpClientPool>(), RegistryWithTestFunction());

        var result = await catalog.LoadAsync(DataPath("plugins.agents.yaml"), CancellationToken.None);
        await result.Agents["PluginAgent"].RunAsync("hi", cancellationToken: CancellationToken.None);

        factory.LastClient!.LastOptions!.Tools.Should().ContainSingle(t => t.Name == "TestFunction");
    }

    [Test]
    public async Task LoadAsync_agent_referencing_unregistered_plugin_throws_with_function_name()
    {
        var catalog = new AgentCatalog(
            new StubChatClientFactory(), NullLoggerFactory.Instance, Substitute.For<IMcpClientPool>(),
            RegistryWithTestFunction());

        var act = async () => await catalog.LoadAsync(DataPath("plugins-undeclared.agents.yaml"), CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowValidationException>().WithMessage("*Ghost*");
    }

    [Test]
    public async Task LoadAsync_sidecar_without_plugins_section_still_works()
    {
        // sample.agents.yaml predates the "plugins" section (Task 11b) and has no such key at all —
        // the backward-compatibility case every pre-existing sidecar must keep satisfying.
        var catalog = new AgentCatalog(
            new StubChatClientFactory(), NullLoggerFactory.Instance, Substitute.For<IMcpClientPool>(),
            new EmptyHostFunctionRegistry());

        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.Agents.Should().ContainKeys("Researcher", "Summarizer");
    }

    [Test]
    public async Task LoadAsync_agent_without_plugin_reference_gets_no_tools()
    {
        var factory = new StubChatClientFactory();
        var catalog = new AgentCatalog(
            factory, NullLoggerFactory.Instance, Substitute.For<IMcpClientPool>(), RegistryWithTestFunction());

        var result = await catalog.LoadAsync(DataPath("plugins.agents.yaml"), CancellationToken.None);
        await result.Agents["NoPluginAgent"].RunAsync("hi", cancellationToken: CancellationToken.None);

        factory.LastClient!.LastOptions!.Tools.Should().BeNull();
    }

    [Test]
    [NotInParallel] // sets the process-wide EnvVarName env var the "filesystem" server's args reference
    public async Task LoadAsync_agent_with_both_mcpServers_and_plugins_gets_both_tool_sets()
    {
        Environment.SetEnvironmentVariable(EnvVarName, "/data");
        try
        {
            var pool = Substitute.For<IMcpClientPool>();
            pool.GetToolsAsync(Arg.Is<IReadOnlyList<string>>(n => n.Contains("filesystem")), Arg.Any<CancellationToken>())
                .Returns(new List<AITool> { new StubTool("list_files") });

            var factory = new StubChatClientFactory();
            var catalog = new AgentCatalog(factory, NullLoggerFactory.Instance, pool, RegistryWithTestFunction());

            var result = await catalog.LoadAsync(DataPath("plugins-and-mcp.agents.yaml"), CancellationToken.None);
            await result.Agents["BothAgent"].RunAsync("hi", cancellationToken: CancellationToken.None);

            factory.LastClient!.LastOptions!.Tools.Should()
                .Contain(t => t.Name == "list_files").And
                .Contain(t => t.Name == "TestFunction");
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVarName, null);
        }
    }

    private sealed class StubTool(string name) : AITool
    {
        public override string Name { get; } = name;
    }
}
