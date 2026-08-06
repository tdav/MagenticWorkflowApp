using AiAgetnsWorkflowV2.Ai;
using AiAgetnsWorkflowV2.Exceptions;
using AiAgetnsWorkflowV2.Tests.Fakes;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiAgetnsWorkflowV2.Tests.Ai;

public class AgentCatalogTests
{
    static string DataPath(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", name);

    [Test]
    public async Task LoadAsync_reads_agents_and_expected_count()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.ExpectedExecutorCount.Should().Be(6);
        result.Agents.Should().ContainKeys("Researcher", "Summarizer");
        result.Agents["Researcher"].Name.Should().Be("Researcher");
    }

    [Test]
    public async Task LoadAsync_resolves_agent_names_case_insensitively()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var result = await catalog.LoadAsync(DataPath("sample.agents.yaml"), CancellationToken.None);

        result.Agents.ContainsKey("researcher").Should().BeTrue();
    }

    [Test]
    public async Task LoadAsync_throws_when_file_is_missing()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var act = async () => await catalog.LoadAsync(DataPath("nope.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    [Test]
    public async Task LoadAsync_throws_when_an_agent_has_no_name()
    {
        var catalog = new AgentCatalog(new StubChatClientFactory(), NullLoggerFactory.Instance);
        var act = async () => await catalog.LoadAsync(DataPath("nameless.agents.yaml"), CancellationToken.None);
        await act.Should().ThrowAsync<WorkflowValidationException>()
                 .WithMessage("*name*");
    }
}
