using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Host-side function catalog for the declarative engine's <c>InvokeFunctionTool</c> action.
/// That action does not go through <see cref="ResponseAgentProvider.Functions"/> — it raises a
/// <c>RequestInfoEvent</c> that the host must answer, and <see cref="RequestInfoHandler"/> looks
/// functions up here by name to do so.
/// </summary>
/// <remarks>Declared in Task 5; implemented in Task 6.</remarks>
public interface IHostFunctionRegistry
{
    IReadOnlyList<AIFunction> Functions { get; }

    bool TryGet(string name, out AIFunction fn);
}
