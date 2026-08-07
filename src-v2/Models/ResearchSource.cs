namespace AiAgetnsWorkflowV2.Models;

/// <summary>One source returned by a web-search tool and cited by a Researcher.</summary>
public sealed record ResearchSource(
    string Title,
    string Url,
    string Snippet);
