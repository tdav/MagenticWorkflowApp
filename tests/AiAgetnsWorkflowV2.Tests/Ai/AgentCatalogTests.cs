using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Mcp;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Ai;

public class AgentCatalogTests
{
    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    // None of the sidecars in this file declare an "mcpServers" section, so the pool substitute
    // is never invoked — it only exists to satisfy AgentCatalog's constructor.
    static IMcpClientPool NoOpMcpPool() => Substitute.For<IMcpClientPool>();

    [Test]
    public async Task LoadAsync_reads_agents_and_expected_count()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, NoOpMcpPool(), new EmptyHostFunctionRegistry());
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.ExpectedExecutorCount.Should().Be(6);
        result.Agents.Should().ContainKeys("Researcher", "Summarizer");
        result.Agents["Researcher"].Name.Should().Be("Researcher");
    }

    [Test]
    public async Task LoadAsync_resolves_agent_names_case_insensitively()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, NoOpMcpPool(), new EmptyHostFunctionRegistry());
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.Agents.ContainsKey("researcher").Should().BeTrue();
    }

    [Test]
    public async Task LoadAsync_throws_when_file_is_missing()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, NoOpMcpPool(), new EmptyHostFunctionRegistry());
        var act = async () => await catalog.LoadAsync(DataPath("nope.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Test]
    public async Task LoadAsync_throws_when_an_agent_has_no_name()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance, NoOpMcpPool(), new EmptyHostFunctionRegistry());
        var act = async () => await catalog.LoadAsync(DataPath("nameless.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<WorkflowValidationException>()
                 .WithMessage("*name*");
    }

    [Test]
    public async Task LoadAsync_applies_temperature_and_max_output_tokens_from_sidecar()
    {
        // sample.agents.yaml's "Summarizer" entry declares temperature: 0.7 and maxOutputTokens: 2048.
        var factory = new StubChatClientFactory();
        var catalog = new AgentCatalog(factory, NullLoggerFactory.Instance, NoOpMcpPool(), new EmptyHostFunctionRegistry());
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        // ChatClientAgentOptions.ChatOptions is not publicly exposed on the built ChatClientAgent, so
        // the per-agent settings are verified end-to-end: run the agent and inspect the ChatOptions the
        // shared FakeChatClient actually received.
        await result.Agents["Summarizer"].RunAsync("hi", cancellationToken: CancellationToken.None);

        factory.LastClient.Should().NotBeNull();
        factory.LastClient!.LastOptions.Should().NotBeNull();
        factory.LastClient.LastOptions!.Temperature.Should().Be(0.7f);
        factory.LastClient.LastOptions.MaxOutputTokens.Should().Be(2048);
    }

    [Test]
    public async Task LoadAsync_model_with_cloud_suffix_matching_global_does_not_warn()
    {
        var factory = new StubChatClientFactory(globalModelId: "glm-5.2");
        var loggerFactory = new RecordingLoggerFactory();
        var catalog = new AgentCatalog(factory, loggerFactory, NoOpMcpPool(), new EmptyHostFunctionRegistry());

        await catalog.LoadAsync(DataPath("model-comparison.agents.yaml"), CancellationToken.None);

        loggerFactory.Entries.Should().NotContain(e =>
            e.Level == LogLevel.Warning && e.Message.Contains("CloudMatch"));
    }

    [Test]
    public async Task LoadAsync_model_differing_from_global_warns()
    {
        var factory = new StubChatClientFactory(globalModelId: "glm-5.2");
        var loggerFactory = new RecordingLoggerFactory();
        var catalog = new AgentCatalog(factory, loggerFactory, NoOpMcpPool(), new EmptyHostFunctionRegistry());

        await catalog.LoadAsync(DataPath("model-comparison.agents.yaml"), CancellationToken.None);

        loggerFactory.Entries.Should().ContainSingle(e =>
            e.Level == LogLevel.Warning && e.Message.Contains("WrongModel"));
    }
}
