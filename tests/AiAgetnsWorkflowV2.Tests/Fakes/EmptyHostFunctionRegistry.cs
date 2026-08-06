using AiAgetnsWorkflowV2.Declarative;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>Test double for <see cref="IHostFunctionRegistry"/> — declares no functions.</summary>
public sealed class EmptyHostFunctionRegistry : IHostFunctionRegistry
{
    public IReadOnlyList<AIFunction> Functions { get; } = [];

    public bool TryGet(string name, out AIFunction fn)
    {
        fn = null!;
        return false;
    }
}
