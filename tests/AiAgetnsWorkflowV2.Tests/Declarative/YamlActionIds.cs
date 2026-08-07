using YamlDotNet.RepresentationModel;

namespace AiAgetnsWorkflowV2.Tests.Declarative;

/// <summary>
/// Walks a workflow YAML file's raw node tree — via <see cref="YamlStream"/>, with no
/// deserialization into typed models — and collects the "id" value of every mapping node that
/// also declares a "kind", at any nesting depth (ConditionGroup branches, elseActions, ...).
/// This is what the AllWorkflowsBuildTests name-for-name check compares against
/// <c>workflow.ReflectExecutors().Keys</c>: a swallowed action disappears from that set while the
/// total executor count may still look plausible.
/// </summary>
/// <remarks>
/// Two id-bearing shapes are deliberately excluded because they are not actions:
/// <list type="bullet">
/// <item>The root trigger (<c>beginDialog</c>/<c>trigger</c>) — it also carries both "kind" and
/// "id", but its id names the workflow, not a step.</item>
/// <item><c>conditions[]</c> entries under a ConditionGroup — they carry "id" and "condition"
/// and "actions", but no "kind" of their own, so the "has kind AND id" filter already excludes
/// them without special-casing.</item>
/// </list>
/// </remarks>
public static class YamlActionIds
{
    public static IReadOnlyList<string> Extract(string yamlPath)
    {
        using var reader = new StreamReader(yamlPath);
        var stream = new YamlStream();
        stream.Load(reader);

        var root = (YamlMappingNode)stream.Documents[0].RootNode;
        var triggerNode = FindChild(root, "beginDialog") ?? FindChild(root, "trigger");

        var ids = new List<string>();
        Walk(root, triggerNode, ids);
        return ids;
    }

    private static void Walk(YamlNode node, YamlNode? triggerNode, List<string> ids)
    {
        switch (node)
        {
            case YamlMappingNode mapping:
                if (!ReferenceEquals(mapping, triggerNode)
                    && FindChild(mapping, "kind") is YamlScalarNode
                    && FindChild(mapping, "id") is YamlScalarNode idScalar)
                {
                    ids.Add(idScalar.Value
                        ?? throw new InvalidOperationException("Action node has a null 'id' value."));
                }

                foreach (var child in mapping.Children)
                {
                    Walk(child.Value, triggerNode, ids);
                }

                break;

            case YamlSequenceNode sequence:
                foreach (var child in sequence.Children)
                {
                    Walk(child, triggerNode, ids);
                }

                break;
        }
    }

    private static YamlNode? FindChild(YamlMappingNode mapping, string key)
    {
        foreach (var child in mapping.Children)
        {
            if (child.Key is YamlScalarNode scalar && scalar.Value == key)
            {
                return child.Value;
            }
        }

        return null;
    }
}
