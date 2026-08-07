using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Exceptions;
using FluentAssertions;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Missing coverage flagged in Task 9's review: V1 had
/// AgentPluginRegistryTests.Constructor_DuplicateName_Throws for the equivalent check, but it was
/// never ported when the registry became <see cref="HostFunctionRegistry"/>.
/// </summary>
public class HostFunctionRegistryTests
{
    [Test]
    public void Constructor_DuplicateFunctionName_Throws()
    {
        var first = AIFunctionFactory.Create(() => "a", name: "dup");
        var second = AIFunctionFactory.Create(() => "b", name: "dup");

        var act = () => new HostFunctionRegistry([first, second]);

        act.Should().Throw<WorkflowValidationException>().WithMessage("*dup*");
    }

    [Test]
    public void Constructor_DuplicateFunctionName_IsCaseInsensitive()
    {
        var first = AIFunctionFactory.Create(() => "a", name: "Dup");
        var second = AIFunctionFactory.Create(() => "b", name: "dup");

        var act = () => new HostFunctionRegistry([first, second]);

        act.Should().Throw<WorkflowValidationException>().WithMessage("*dup*");
    }
}
