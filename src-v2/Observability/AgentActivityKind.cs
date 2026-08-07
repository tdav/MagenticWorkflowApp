namespace AiAgetnsWorkflowV2.Observability;

/// <summary>
/// Marker for the kind of activity an agent raised. Ported from V1 verbatim; not consumed by any
/// caller there either — kept for parity with the V1 surface this namespace mirrors.
/// </summary>
public enum AgentActivityKind
{
    TurnStarted,
    Chunk,
    TurnCompleted,
    ToolCall,
    ManagerDecision,
    ExecutorFailed,
    WorkflowError,
    WorkflowOutput,
}
