namespace AiAgetnsWorkflowV2.Models;

/// <summary>Output of a single Researcher run for one <see cref="ResearchPlanItem"/>.</summary>
public sealed record ResearchFinding(
    string SubQuestion,
    List<ResearchSource> Sources,
    string Summary);
