using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Declarative.Functions;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Models;
using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Regression coverage for <see cref="DeepResearchFunction.ValidateRoles"/>: a sidecar missing
/// one of the five roles must fail loudly instead of silently running with an empty agent
/// (YamlDotNet leaves a missing mapping key as the property's default, not a deserialization error).
/// </summary>
public class DeepResearchFunctionTests
{
    private static DeepResearchConfiguration ValidConfig() => new()
    {
        Clarifier = new AgentDefinition { Name = "Clarifier", Instructions = "Ask clarifying questions." },
        Planner = new AgentDefinition { Name = "Planner", Instructions = "Produce a research plan." },
        Researcher = new AgentDefinition { Name = "Researcher", Instructions = "Search the web." },
        Critic = new AgentDefinition { Name = "Critic", Instructions = "Judge coverage." },
        Synthesizer = new AgentDefinition { Name = "Synthesizer", Instructions = "Write the report." },
    };

    [Test]
    public void ValidateRoles_AllRolesComplete_DoesNotThrow()
    {
        var act = () => DeepResearchFunction.ValidateRoles(ValidConfig(), "sidecar.yaml");
        act.Should().NotThrow();
    }

    [Test]
    public void ValidateRoles_MissingRoleName_ThrowsNamingTheRole()
    {
        var config = ValidConfig();
        config.Critic = new AgentDefinition { Name = "   ", Instructions = "Judge coverage." };

        var act = () => DeepResearchFunction.ValidateRoles(config, "sidecar.yaml");

        act.Should().Throw<WorkflowValidationException>()
           .WithMessage("*Critic*").And.Message.Should().Contain("name");
    }

    [Test]
    public void ValidateRoles_MissingRoleInstructions_ThrowsNamingTheRole()
    {
        var config = ValidConfig();
        config.Researcher = new AgentDefinition { Name = "Researcher", Instructions = "" };

        var act = () => DeepResearchFunction.ValidateRoles(config, "sidecar.yaml");

        act.Should().Throw<WorkflowValidationException>()
           .WithMessage("*Researcher*").And.Message.Should().Contain("instructions");
    }

    [Test]
    public void ValidateRoles_RoleEntirelyAbsentFromYaml_DefaultsToEmptyAndThrows()
    {
        // Simulates YamlDotNet's actual behavior for a sidecar that omits a role mapping entirely:
        // the property keeps its class-default AgentDefinition (empty Name/Instructions), not null.
        var config = ValidConfig();
        config.Synthesizer = new AgentDefinition();

        var act = () => DeepResearchFunction.ValidateRoles(config, "sidecar.yaml");

        act.Should().Throw<WorkflowValidationException>().WithMessage("*Synthesizer*");
    }
}
