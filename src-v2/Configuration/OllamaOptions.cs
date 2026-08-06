namespace AiAgetnsWorkflowV2.Configuration;

/// <summary>Ollama Cloud connection settings, bound from the "Ollama" configuration section.</summary>
public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    /// <summary>Host root, e.g. "https://ollama.com". Must NOT include "/api" — OllamaSharp appends it.</summary>
    public string Endpoint { get; set; } = "https://ollama.com";

    /// <summary>Model tag without the ":cloud" suffix, e.g. "glm-5.2".</summary>
    public string Model { get; set; } = "glm-5.2";

    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Normalised base address: trailing slashes and a trailing "/api" removed.</summary>
    public Uri BaseUri()
    {
        var trimmed = this.Endpoint.TrimEnd('/');
        if (trimmed.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return new Uri(trimmed);
    }

    /// <summary>Model tag as Ollama Cloud expects it on a direct call: the ":cloud" suffix is stripped.</summary>
    public string NormalisedModel() =>
        this.Model.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase)
            ? this.Model[..^6]
            : this.Model;
}
