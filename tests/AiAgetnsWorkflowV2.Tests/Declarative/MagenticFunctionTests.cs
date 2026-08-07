using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Declarative.Functions;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

public class MagenticFunctionTests
{
    private static MagenticFunction CreateSut(IAgentCatalogAccessor accessor) =>
        new(accessor, NullLogger<MagenticFunction>.Instance);

    private static IDisposable PushCatalog(IAgentCatalogAccessor accessor, params StubAgent[] agents) =>
        accessor.Push(agents.ToDictionary(a => a.Name, AIAgent (a) => a));

    [Test]
    public void BuildWorkflow_AddsParticipants_InTheGivenOrder()
    {
        // MagenticWorkflowBuilder exposes no property listing its added participants, but the built
        // Workflow does: ReflectExecutors() keys are "{AgentName}_{guid}", one per participant, in
        // AddParticipants call order (verified experimentally against SDK 1.13 — see task-7-report.md).
        // Assumption: Dictionary<string, ExecutorBinding> (the concrete type ReflectExecutors() returns)
        // enumerates in insertion order. That is CLR implementation behavior, not a documented contract —
        // if a future SDK version changes iteration order, this test needs rewriting, not just retuning.
        var accessor = new AgentCatalogAccessor();
        var manager = new StubAgent("Manager", "manager reply");
        var b = new StubAgent("B", "b reply");
        var a = new StubAgent("A", "a reply");
        var c = new StubAgent("C", "c reply");
        using var scope = PushCatalog(accessor, manager, b, a, c);

        var sut = CreateSut(accessor);
        var workflow = sut.BuildWorkflow("Manager", "B,A,C", maxRounds: 5, maxStalls: 3, maxResets: 2, requirePlanSignoff: false);

        var participantKeys = workflow.ReflectExecutors().Keys
            .Where(id => id != workflow.StartExecutorId)
            .ToList();

        participantKeys.Should().HaveCount(3);
        participantKeys[0].Should().StartWith("B_");
        participantKeys[1].Should().StartWith("A_");
        participantKeys[2].Should().StartWith("C_");
    }

    [Test]
    public void AsAIFunction_Description_DisclosesAutomaticPlanApproval()
    {
        // Guards against someone rewriting the description and dropping the disclosure that
        // requirePlanSignoff never gets a real human reviewer — see MagenticFunction.HandleRequestAsync.
        var accessor = new AgentCatalogAccessor();
        var sut = CreateSut(accessor);

        var description = sut.AsAIFunction().Description;

        description.Should().Contain("requirePlanSignoff").And.Contain("approved automatically");
    }

    [Test]
    public void BuildWorkflow_UnknownManagerName_ThrowsWithKnownNamesListed()
    {
        var accessor = new AgentCatalogAccessor();
        var a = new StubAgent("A", "a reply");
        var b = new StubAgent("B", "b reply");
        using var scope = PushCatalog(accessor, a, b);

        var sut = CreateSut(accessor);
        var act = () => sut.BuildWorkflow("Ghost", "A,B", maxRounds: 5, maxStalls: 3, maxResets: 2, requirePlanSignoff: false);

        act.Should().Throw<WorkflowValidationException>()
           .WithMessage("*Ghost*")
           .Which.Message.Should().Contain("A").And.Contain("B");
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public void BuildWorkflow_MaxRoundsNotPositive_Throws(int maxRounds)
    {
        var accessor = new AgentCatalogAccessor();
        var sut = CreateSut(accessor);

        // Validation runs before the catalog is even consulted, so no Push is needed here.
        var act = () => sut.BuildWorkflow("Manager", "A", maxRounds, maxStalls: 3, maxResets: 2, requirePlanSignoff: false);

        act.Should().Throw<WorkflowValidationException>().WithMessage("*maxRounds*");
    }

    [Test]
    public void BuildWorkflow_NegativeMaxStalls_Throws()
    {
        var accessor = new AgentCatalogAccessor();
        var sut = CreateSut(accessor);

        var act = () => sut.BuildWorkflow("Manager", "A", maxRounds: 5, maxStalls: -1, maxResets: 2, requirePlanSignoff: false);

        act.Should().Throw<WorkflowValidationException>().WithMessage("*maxStalls*");
    }

    [Test]
    public void BuildWorkflow_NegativeMaxResets_Throws()
    {
        var accessor = new AgentCatalogAccessor();
        var sut = CreateSut(accessor);

        var act = () => sut.BuildWorkflow("Manager", "A", maxRounds: 5, maxStalls: 3, maxResets: -1, requirePlanSignoff: false);

        act.Should().Throw<WorkflowValidationException>().WithMessage("*maxResets*");
    }

    [Test]
    public async Task RunMagenticAsync_WithStubAgents_CompletesAndReturnsNonEmptyText()
    {
        // No live model involved: StubAgent's manager reply is not valid JSON, which drives the real
        // Magentic orchestrator through a stall/replan cycle (matching the gpt-oss caveat this
        // function's description warns about) before it still reaches a final WorkflowOutputEvent.
        // This is the end-to-end run-time check for the TurnToken + WatchStreamAsync + auto-approve
        // plumbing in RunMagenticAsync that the BuildWorkflow-only tests above don't exercise.
        var accessor = new AgentCatalogAccessor();
        var manager = new StubAgent("Manager", "not json, just plain text");
        var worker = new StubAgent("Worker", "worker reply");
        using var scope = PushCatalog(accessor, manager, worker);

        var sut = CreateSut(accessor);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var runTask = sut.RunMagenticAsync(
            "Manager", "Worker", "do the thing", maxRounds: 3, maxStalls: 1, maxResets: 1, requirePlanSignoff: true);
        var completed = await Task.WhenAny(runTask, Task.Delay(Timeout.Infinite, cts.Token));

        completed.Should().Be(runTask, "the run must not hang waiting for a plan review nobody answers");
        var result = await runTask;
        result.Should().NotBeNullOrEmpty();
    }
}
