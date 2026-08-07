using System.Globalization;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Declarative;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Regression guard for workflow-conditional.yaml's branch reachability. AllWorkflowsBuildTests
/// only proves the graph builds with the declared shape — its own remarks say it does NOT catch a
/// reversed Power Fx "in" comparison: "technical" in Lower(text) is correct (needle on the left),
/// but Lower(text) in "technical" parses fine, the graph builds with the right executor count and
/// every id present, and at runtime every ConditionGroup branch is false, silently falling through
/// to elseActions. This test drives the real YAML file through InProcessExecution with a hand-built
/// classifier agent (StubAgent, no live model) and asserts which InvokeAzureAgent action actually
/// fired, by executor id — the one signal a reversed condition would flip.
/// </summary>
public class WorkflowConditionalRoutingTests
{
    private static readonly string YamlPath =
        Path.Combine(AppContext.BaseDirectory, "workflows", "workflow-conditional.yaml");

    // Mirrors the six agent names declared in workflow-conditional.agents.yaml. Only
    // TicketClassifierAgent's reply is varied per test case below — routing depends solely on
    // Local.ClassifierOut's text, so every other agent's reply is a fixed placeholder.
    private static Dictionary<string, AIAgent> BuildAgents(string classifierReply) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["TicketAnalyzerAgent"] = new StubAgent("TicketAnalyzerAgent", "analyzed"),
            ["TicketClassifierAgent"] = new StubAgent("TicketClassifierAgent", classifierReply),
            ["TechnicalSupportAgent"] = new StubAgent("TechnicalSupportAgent", "technical reply"),
            ["BillingSupportAgent"] = new StubAgent("BillingSupportAgent", "billing reply"),
            ["GeneralInquiryAgent"] = new StubAgent("GeneralInquiryAgent", "general reply"),
            ["ResponseGeneratorAgent"] = new StubAgent("ResponseGeneratorAgent", "final reply"),
        };

    /// <summary>Runs workflow-conditional.yaml and returns the executor id of every InvokeAzureAgent action that fired.</summary>
    private static async Task<List<string>> RunAndCollectAgentExecutorIdsAsync(string classifierReply)
    {
        // Power Fx (ConditionGroup's "condition:" expressions) parses literals in the current
        // thread's culture — pin InvariantCulture the same way AllWorkflowsBuildTests does, since
        // TUnit does not run this on a thread that went through Program.Main's setup.
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        var agents = BuildAgents(classifierReply);
        var options = new DeclarativeWorkflowOptions(new OllamaResponseAgentProvider(agents))
        {
            LoggerFactory = NullLoggerFactory.Instance,
        };

        using var reader = new StreamReader(YamlPath);
        var workflow = DeclarativeWorkflowBuilder.Build<string>(reader, options);

        await using var run = await InProcessExecution.RunStreamingAsync(workflow, "hi").ConfigureAwait(false);

        var executorIds = new List<string>();
        await foreach (var evt in run.WatchStreamAsync().ConfigureAwait(false))
        {
            if (evt is AgentResponseEvent response)
            {
                executorIds.Add(response.ExecutorId ?? "?");
            }
        }

        return executorIds;
    }

    [Test]
    public async Task Routes_to_TechnicalSupportAgent_when_classifier_says_technical()
    {
        var executorIds = await RunAndCollectAgentExecutorIdsAsync("This looks like a technical problem.");

        executorIds.Should().Contain("invoke_technical_support");
        executorIds.Should().NotContain("invoke_billing_support");
        executorIds.Should().NotContain("invoke_general_inquiry");
        executorIds.Should().NotContain("invoke_technical_support_fallback");
    }

    [Test]
    public async Task Routes_to_BillingSupportAgent_when_classifier_says_billing()
    {
        var executorIds = await RunAndCollectAgentExecutorIdsAsync("This is a billing dispute.");

        executorIds.Should().Contain("invoke_billing_support");
        executorIds.Should().NotContain("invoke_technical_support");
        executorIds.Should().NotContain("invoke_general_inquiry");
        executorIds.Should().NotContain("invoke_technical_support_fallback");
    }

    [Test]
    public async Task Routes_to_GeneralInquiryAgent_when_classifier_says_general()
    {
        var executorIds = await RunAndCollectAgentExecutorIdsAsync("Just a general question about the account.");

        executorIds.Should().Contain("invoke_general_inquiry");
        executorIds.Should().NotContain("invoke_technical_support");
        executorIds.Should().NotContain("invoke_billing_support");
        executorIds.Should().NotContain("invoke_technical_support_fallback");
    }

    [Test]
    public async Task Falls_back_to_TechnicalSupportAgent_when_classifier_has_no_recognised_keyword()
    {
        // toOptions[0] fallback, ported from V1's SequentialWorkflowExecutor.ConditionalRoute — see
        // the routing-decision comment in workflow-conditional.agents.yaml.
        var executorIds = await RunAndCollectAgentExecutorIdsAsync("Not sure what to call this one.");

        executorIds.Should().Contain("invoke_technical_support_fallback");
        executorIds.Should().NotContain("invoke_technical_support");
        executorIds.Should().NotContain("invoke_billing_support");
        executorIds.Should().NotContain("invoke_general_inquiry");
    }
}
