using AiAgetnsWorkflowV2.Configuration;
using FluentAssertions;

namespace AiAgetnsWorkflowV2.Tests.Configuration;

public class OllamaOptionsTests
{
    [Test]
    [Arguments("https://ollama.com", "https://ollama.com/")]
    [Arguments("https://ollama.com/", "https://ollama.com/")]
    [Arguments("https://ollama.com/api", "https://ollama.com/")]
    [Arguments("https://ollama.com/api/", "https://ollama.com/")]
    public async Task BaseUri_strips_trailing_api_and_slashes(string input, string expected)
    {
        var options = new OllamaOptions { Endpoint = input };
        options.BaseUri().ToString().Should().Be(expected);
        await Task.CompletedTask;
    }

    [Test]
    [Arguments("glm-5.2:cloud", "glm-5.2")]
    [Arguments("glm-5.2", "glm-5.2")]
    [Arguments("gpt-oss:120b", "gpt-oss:120b")]
    public async Task NormalisedModel_strips_cloud_suffix_only(string input, string expected)
    {
        var options = new OllamaOptions { Model = input };
        options.NormalisedModel().Should().Be(expected);
        await Task.CompletedTask;
    }
}
