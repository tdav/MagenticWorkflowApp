using Microsoft.Agents.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// <see cref="IAgentCatalogAccessor"/> backed by <see cref="AsyncLocal{T}"/>: the value flows with
/// the async call stack (including through the event loop in <see cref="WorkflowRunner.RunAsync"/>
/// and into <see cref="RequestInfoHandler"/>) without leaking across unrelated calls.
/// </summary>
public sealed class AgentCatalogAccessor : IAgentCatalogAccessor
{
    private static readonly AsyncLocal<IReadOnlyDictionary<string, AIAgent>?> current = new();

    public IReadOnlyDictionary<string, AIAgent> Current => current.Value
        ?? throw new InvalidOperationException(
            "No agent catalog is active for the current workflow run. WorkflowRunner.RunAsync must " +
            "call Push before a host function that needs the catalog can run.");

    public IDisposable Push(IReadOnlyDictionary<string, AIAgent> agents)
    {
        var previous = current.Value;
        current.Value = agents;
        return new PopScope(previous);
    }

    private sealed class PopScope : IDisposable
    {
        private readonly IReadOnlyDictionary<string, AIAgent>? previous;

        public PopScope(IReadOnlyDictionary<string, AIAgent>? previous) => this.previous = previous;

        public void Dispose() => current.Value = this.previous;
    }
}
