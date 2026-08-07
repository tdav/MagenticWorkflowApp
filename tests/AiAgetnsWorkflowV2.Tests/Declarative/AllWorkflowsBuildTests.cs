using System.Globalization;
using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Plugins;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Task 18: the project's main degeneration guard. The declarative engine (1.13.0) silently
/// ignores unrecognised YAML keys below the root instead of throwing — a malformed file collapses
/// into a degenerate one- or two-executor graph and looks exactly like success. This test builds
/// every one of the eleven shipped workflows and checks the resulting graph has both the declared
/// shape (executor count) AND every declared action id — see YamlActionIds' remarks for why the
/// id check is the load-bearing one and the count alone is not.
///
/// What this test does NOT catch: condition correctness. Power Fx's "in" operator takes the
/// needle on its LEFT, so a reversed "X in Y" comparison parses fine, the graph builds with the
/// right shape, every id is present — and at runtime every branch is false and execution falls
/// through to elseActions. workflow-conditional's branches were verified reachable separately, by
/// actually running the workflow (Task 13); this test only proves the graph exists, not that its
/// conditions are correct.
/// </summary>
public class AllWorkflowsBuildTests
{
    // Referenced by "${MCP_FS_ROOT}" in workflow-with-mcp.agents.yaml and
    // workflow-mixed.agents.yaml's "mcpServers" section. EnvVarSubstitution throws if it is unset,
    // so the value cannot depend on whatever the host machine happens to have — this test sets it
    // itself for every case (harmless for the other nine files, which never reference it).
    private const string McpFsRootEnvVar = "MCP_FS_ROOT";

    [Test]
    [NotInParallel] // sets the process-wide MCP_FS_ROOT env var used by two of the eleven cases
    [Arguments("workflow-sequential.yaml")]
    [Arguments("workflow-with-plugins.yaml")]
    [Arguments("workflow-with-mcp.yaml")]
    [Arguments("workflow-mixed.yaml")]
    [Arguments("workflow-conditional.yaml")]
    [Arguments("workflow-concurrent.yaml")]
    [Arguments("workflow-simple.yaml")]
    [Arguments("workflow-config.yaml")]
    [Arguments("workflow-sum.yaml")]
    [Arguments("workflow-advanced.yaml")]
    [Arguments("workflow-deep-research.yaml")]
    public async Task Workflow_builds_with_the_declared_executor_count(string fileName)
    {
        // Power Fx (used by ConditionGroup's "condition:" expressions) parses literals in the
        // current thread's culture. DeclarativeWorkflowBuilder.Build runs on whatever thread TUnit
        // schedules this test on, which never goes through Program.Main's InvariantCulture setup —
        // on a ru-RU machine, list/argument separators differ and parsing throws. Set it here.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        Environment.SetEnvironmentVariable(McpFsRootEnvVar, "/data");
        try
        {
            var yamlPath = Path.Combine(AppContext.BaseDirectory, "workflows", fileName);
            var sidecarPath = Path.ChangeExtension(yamlPath, null) + ".agents.yaml";

            File.Exists(yamlPath).Should().BeTrue($"{fileName} must be copied to output");
            File.Exists(sidecarPath).Should().BeTrue($"{fileName} must have an agents sidecar");

            // No MCP server is ever actually started: IMcpClientPool is substituted, so the "npx"
            // stdio server workflow-with-mcp/workflow-mixed declare never launches a real process.
            var mcpPool = Substitute.For<IMcpClientPool>();
            mcpPool.GetToolsAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
                .Returns(new List<AITool>());

            // GetCurrentTime/GetWeather are the only two host functions any sidecar's "plugins"
            // section references (see workflow-with-plugins, workflow-mixed, workflow-conditional,
            // workflow-simple, workflow-advanced, workflow-sequential) — AgentCatalog.LoadAsync
            // throws WorkflowValidationException for an unregistered plugin name, so both must be
            // present even for files that only use one of them.
            var hostFunctions = new HostFunctionRegistry(new AIFunction[]
            {
                new TimePlugin().AsAIFunction(),
                new WeatherPlugin().AsAIFunction(),
            });

            var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, mcpPool, hostFunctions);
            var catalogResult = await catalog.LoadAsync(sidecarPath, CancellationToken.None);

            catalogResult.ExpectedExecutorCount.Should().BeGreaterThan(1,
                "a declared count of 0 or 1 would make the degeneration guard useless");

            var options = new DeclarativeWorkflowOptions(
                new OllamaResponseAgentProvider(catalogResult.Agents));
            using var reader = new StreamReader(yamlPath);
            var workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);

            var executorIds = workflow.ReflectExecutors().Keys.ToHashSet(StringComparer.Ordinal);

            executorIds.Should().HaveCount(catalogResult.ExpectedExecutorCount);

            // The count alone is circular if someone derives it from a broken build, so also assert
            // that every action id written in the YAML actually became an executor. A silently
            // swallowed action disappears from this set while the total may still look plausible.
            var declaredIds = YamlActionIds.Extract(yamlPath);
            declaredIds.Should().NotBeEmpty($"{fileName} must declare at least one action id");
            foreach (var declaredId in declaredIds)
            {
                executorIds.Should().Contain(declaredId,
                    $"action '{declaredId}' is declared in {fileName} but produced no executor");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(McpFsRootEnvVar, null);
        }
    }
}
