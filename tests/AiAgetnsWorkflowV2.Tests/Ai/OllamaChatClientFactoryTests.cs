using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Configuration;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AiAgetnsWorkflowV2.Tests.Ai;

public class OllamaChatClientFactoryTests
{
    static OllamaChatClientFactory CreateSut(string apiKey = "test-key") =>
        new(Options.Create(new OllamaOptions
        {
            Endpoint = "https://ollama.com",
            Model = "glm-5.2:cloud",
            ApiKey = apiKey,
        }), new ContextBudgetConfiguration(), NullLoggerFactory.Instance);

    [Test]
    public async Task Create_returns_a_chat_client()
    {
        using var client = CreateSut().Create();
        client.Should().BeAssignableTo<IChatClient>();
        await Task.CompletedTask;
    }

    [Test]
    public async Task Create_throws_when_api_key_is_missing()
    {
        var act = () => CreateSut(apiKey: "   ").Create();
        act.Should().Throw<InvalidOperationException>()
           .WithMessage("*Ollama:ApiKey*");
        await Task.CompletedTask;
    }
}
