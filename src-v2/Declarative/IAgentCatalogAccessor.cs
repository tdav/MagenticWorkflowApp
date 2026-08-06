using Microsoft.Agents.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Ambient accessor for the agent catalog of the workflow run currently executing on this async
/// flow. <see cref="WorkflowRunner"/> pushes the catalog it just loaded before starting a run;
/// host functions invoked deep inside <see cref="RequestInfoHandler"/> — same async call stack,
/// different stack frame — read it back to resolve agents by name.
/// </summary>
/// <remarks>
/// A DI-registered service, not a plain static field: the catalog only exists for the duration of
/// one <see cref="WorkflowRunner.RunAsync"/> call, and two concurrent runs sharing the same DI
/// singletons must never see each other's agents. Task 7's <c>RunMagentic</c> host function reuses
/// this same accessor.
/// </remarks>
public interface IAgentCatalogAccessor
{
    /// <summary>The catalog pushed by the innermost active <see cref="Push"/> call on this async flow.</summary>
    IReadOnlyDictionary<string, AIAgent> Current { get; }

    /// <summary>Makes <paramref name="agents"/> the active catalog until the returned scope is disposed.</summary>
    IDisposable Push(IReadOnlyDictionary<string, AIAgent> agents);
}
