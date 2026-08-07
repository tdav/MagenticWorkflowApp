using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// If <see cref="YamlActionIds.Extract"/> silently returned only top-level action ids, every
/// AllWorkflowsBuildTests case would still go green — a shorter-than-declared list still passes a
/// "contains" loop over itself, it just proves less. workflow-conditional.yaml is the one file
/// with real nesting (ConditionGroup -> conditions[].actions[] and elseActions[]), so it is the
/// only file that can catch that failure mode; these tests pin the helper's behaviour on it
/// directly instead of relying on AllWorkflowsBuildTests to notice indirectly.
/// </summary>
public class YamlActionIdsTests
{
    static string WorkflowPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "workflows", name);

    [Test]
    public void Extract_finds_action_ids_nested_two_levels_inside_a_ConditionGroup()
    {
        var ids = YamlActionIds.Extract(WorkflowPath("workflow-conditional.yaml"));

        // route_ticket is a ConditionGroup; conditions[0].actions[0] and elseActions[0] are two
        // nesting levels below it. A helper that only walked top-level "actions:" would never see
        // these.
        ids.Should().Contain("invoke_technical_support"); // conditions[0].actions[0]
        ids.Should().Contain("invoke_billing_support");   // conditions[1].actions[0]
        ids.Should().Contain("invoke_general_inquiry");   // conditions[2].actions[0]
        ids.Should().Contain("invoke_technical_support_fallback"); // elseActions[0]
    }

    [Test]
    public void Extract_returns_exactly_the_ten_declared_action_ids_for_workflow_conditional()
    {
        // Every "kind:" node in the file, counted by hand against the source: SetTextVariable(1) +
        // InvokeAzureAgent(analyzer, classifier, technical, billing, general, fallback,
        // response_generator = 7) + ConditionGroup(1) + SendActivity(1) = 10. A count of 6 would
        // mean only the top-level actions were walked (the four nested InvokeAzureAgent ids
        // missing); a count of 13 would mean the three "conditions[]" entries (which carry "id"
        // but no "kind") leaked in.
        var ids = YamlActionIds.Extract(WorkflowPath("workflow-conditional.yaml"));

        ids.Should().HaveCount(10);
        ids.Should().OnlyHaveUniqueItems();
    }

    [Test]
    public void Extract_excludes_the_trigger_id_and_the_conditions_entry_ids()
    {
        var ids = YamlActionIds.Extract(WorkflowPath("workflow-conditional.yaml"));

        // "workflow_conditional" is beginDialog's own id (the trigger, not an action) — it also
        // carries "kind: OnConversationStart" so a naive "has kind and id" walk without the
        // trigger exclusion would wrongly include it.
        ids.Should().NotContain("workflow_conditional");

        // c_technical/c_billing/c_general are conditions[].id — they carry "id" and "condition"
        // and "actions" but no "kind" of their own, so the "has kind AND id" filter already
        // excludes them; this pins that behaviour explicitly.
        ids.Should().NotContain("c_technical");
        ids.Should().NotContain("c_billing");
        ids.Should().NotContain("c_general");
    }
}
