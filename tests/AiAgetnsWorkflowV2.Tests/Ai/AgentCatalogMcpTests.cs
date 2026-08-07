using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Ai;

/// <summary>
/// Task 9b: an agent binds MCP tools to itself by referencing server names declared in the
/// sidecar's "mcpServers" section. <see cref="IMcpClientPool"/> is substituted throughout — no
/// test here ever starts a real MCP process.
/// </summary>
public class AgentCatalogMcpTests
{
    private const string EnvVarName = "AIAGENTS_TEST_MCP_ROOT";

    // Distinct from EnvVarName so this test's Environment.SetEnvironmentVariable calls never
    // race against the other tests in this class that run in parallel and set EnvVarName to a
    // different value.
    private const string EnvVarNameForEnvBlock = "AIAGENTS_TEST_MCP_TOKEN";

    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    [Test]
    [NotInParallel] // shares the process-wide EnvVarName env var with other tests in this class
    public async Task LoadAsync_agent_with_declared_mcp_server_gets_tools_in_chat_options()
    {
        Environment.SetEnvironmentVariable(EnvVarName, "/data");
        try
        {
            var pool = Substitute.For<IMcpClientPool>();
            pool.GetToolsAsync(Arg.Is<IReadOnlyList<string>>(n => n.Contains("filesystem")), Arg.Any<CancellationToken>())
                .Returns(new List<AITool> { new StubTool("list_files") });

            var factory = new StubChatClientFactory();
            var catalog = new AgentCatalog(factory, NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

            var result = await catalog.LoadAsync(DataPath("mcp.agents.yaml"), CancellationToken.None);
            await result.Agents["FsAgent"].RunAsync("hi", cancellationToken: CancellationToken.None);

            factory.LastClient!.LastOptions!.Tools.Should().ContainSingle(t => t.Name == "list_files");
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVarName, null);
        }
    }

    [Test]
    [NotInParallel] // shares the process-wide EnvVarName env var with other tests in this class
    public async Task LoadAsync_agent_without_mcp_reference_gets_no_tools()
    {
        Environment.SetEnvironmentVariable(EnvVarName, "/data");
        try
        {
            var pool = Substitute.For<IMcpClientPool>();
            pool.GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
                .Returns(new List<AITool> { new StubTool("list_files") });

            var factory = new StubChatClientFactory();
            var catalog = new AgentCatalog(factory, NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

            var result = await catalog.LoadAsync(DataPath("mcp.agents.yaml"), CancellationToken.None);
            await result.Agents["PlainAgent"].RunAsync("hi", cancellationToken: CancellationToken.None);

            factory.LastClient!.LastOptions!.Tools.Should().BeNull();
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVarName, null);
        }
    }

    [Test]
    public async Task LoadAsync_agent_referencing_undeclared_mcp_server_throws_with_server_name()
    {
        var pool = Substitute.For<IMcpClientPool>();
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

        var act = async () => await catalog.LoadAsync(DataPath("mcp-undeclared.agents.yaml"), CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowValidationException>().WithMessage("*ghost*");
        await pool.DidNotReceive().GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LoadAsync_sidecar_without_mcp_servers_section_still_works()
    {
        // sample.agents.yaml predates Task 9b and has no "mcpServers" key at all — the
        // backward-compatibility case every pre-existing sidecar must keep satisfying.
        var pool = Substitute.For<IMcpClientPool>();
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.Agents.Should().ContainKeys("Researcher", "Summarizer");
        await pool.DidNotReceive().RegisterServersAsync(Arg.Any<IReadOnlyList<McpServerConfiguration>>(), Arg.Any<CancellationToken>());
        await pool.DidNotReceive().GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    [NotInParallel] // shares the process-wide EnvVarName env var with other tests in this class
    public async Task LoadAsync_substitutes_env_vars_in_mcp_server_args_before_registering()
    {
        Environment.SetEnvironmentVariable(EnvVarName, "C:\\mcp-data");
        try
        {
            var pool = Substitute.For<IMcpClientPool>();
            IReadOnlyList<McpServerConfiguration>? captured = null;
            pool.RegisterServersAsync(Arg.Do<IReadOnlyList<McpServerConfiguration>>(s => captured = s), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            pool.GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
                .Returns(new List<AITool>());

            var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());
            await catalog.LoadAsync(DataPath("mcp.agents.yaml"), CancellationToken.None);

            captured.Should().NotBeNull();
            captured!.Single(s => s.Name == "filesystem").Args.Should().Contain("C:\\mcp-data");
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVarName, null);
        }
    }

    [Test]
    public async Task LoadAsync_missing_env_var_in_mcp_server_args_throws_with_var_name()
    {
        var pool = Substitute.For<IMcpClientPool>();
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

        var act = async () => await catalog.LoadAsync(DataPath("mcp-missing-envvar.agents.yaml"), CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowValidationException>()
                 .WithMessage("*AIAGENTS_TEST_MCP_ROOT_MISSING_XYZ*");
        await pool.DidNotReceive().RegisterServersAsync(Arg.Any<IReadOnlyList<McpServerConfiguration>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LoadAsync_substitutes_env_vars_in_mcp_server_env_before_registering()
    {
        Environment.SetEnvironmentVariable(EnvVarNameForEnvBlock, "secret-token-value");
        try
        {
            var pool = Substitute.For<IMcpClientPool>();
            IReadOnlyList<McpServerConfiguration>? captured = null;
            pool.RegisterServersAsync(Arg.Do<IReadOnlyList<McpServerConfiguration>>(s => captured = s), Arg.Any<CancellationToken>())
                .Returns(Task.CompletedTask);
            pool.GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
                .Returns(new List<AITool>());

            var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());
            await catalog.LoadAsync(DataPath("mcp-env.agents.yaml"), CancellationToken.None);

            captured.Should().NotBeNull();
            captured!.Single(s => s.Name == "filesystem").Env.Should().Contain("API_TOKEN", "secret-token-value");
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVarNameForEnvBlock, null);
        }
    }

    [Test]
    public async Task LoadAsync_missing_env_var_in_mcp_server_env_throws_with_var_name()
    {
        var pool = Substitute.For<IMcpClientPool>();
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

        var act = async () => await catalog.LoadAsync(DataPath("mcp-missing-envvar-in-env.agents.yaml"), CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowValidationException>()
                 .WithMessage("*AIAGENTS_TEST_MCP_ROOT_MISSING_XYZ*");
        await pool.DidNotReceive().RegisterServersAsync(Arg.Any<IReadOnlyList<McpServerConfiguration>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task LoadAsync_duplicate_mcp_server_name_throws_with_server_name()
    {
        var pool = Substitute.For<IMcpClientPool>();
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, pool, new EmptyHostFunctionRegistry());

        var act = async () => await catalog.LoadAsync(DataPath("mcp-duplicate-server.agents.yaml"), CancellationToken.None);

        await act.Should().ThrowAsync<WorkflowValidationException>().WithMessage("*filesystem*");
        await pool.DidNotReceive().RegisterServersAsync(Arg.Any<IReadOnlyList<McpServerConfiguration>>(), Arg.Any<CancellationToken>());
    }

    private sealed class StubTool(string name) : AITool
    {
        public override string Name { get; } = name;
    }
}
