namespace AiAgetnsWorkflowV2.Declarative;

/// <summary>
/// Raised when a YAML file builds into a graph that does not match its declared shape.
/// The 1.13.0 engine ignores unrecognised keys below the root without any error, so a
/// malformed file silently produces a degenerate one-executor graph.
/// </summary>
public sealed class WorkflowSchemaException : Exception
{
    public WorkflowSchemaException(string message) : base(message) { }
}
