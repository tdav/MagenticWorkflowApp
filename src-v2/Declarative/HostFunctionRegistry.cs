using AiAgetnsWorkflowV2.Exceptions;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Case-insensitive <see cref="AIFunction"/> catalog for the <c>InvokeFunctionTool</c> action.
/// Built once at startup from every <see cref="AIFunction"/> registered in DI (see
/// <c>Program.ConfigureServices</c>); a duplicate name fails fast rather than silently shadowing
/// one function with another.
/// </summary>
public sealed class HostFunctionRegistry : IHostFunctionRegistry
{
    private readonly Dictionary<string, AIFunction> byName = new(StringComparer.OrdinalIgnoreCase);

    public HostFunctionRegistry(IEnumerable<AIFunction> functions)
    {
        var all = functions.ToList();
        foreach (var fn in all)
        {
            if (!this.byName.TryAdd(fn.Name, fn))
            {
                throw new WorkflowValidationException($"Duplicate host function name '{fn.Name}'.");
            }
        }

        this.Functions = all;
    }

    public IReadOnlyList<AIFunction> Functions { get; }

    public bool TryGet(string name, out AIFunction fn) => this.byName.TryGetValue(name, out fn!);
}
