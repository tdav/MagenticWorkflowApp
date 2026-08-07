using AiAgetnsWorkflowV2.Configuration;
using AiAgetnsWorkflowV2.Declarative;
using AiAgetnsWorkflowV2.Plugins;
using FluentAssertions;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace AiAgetnsWorkflowV2.Tests.Plugins;

/// <summary>
/// Replaces V1's AgentPluginRegistryTests: V2 has no separate plugin registry (see task-9-report.md
/// — plugins feed <see cref="IHostFunctionRegistry"/> directly via <c>AsAIFunction()</c>, the same
/// bridge <see cref="AiAgetnsWorkflowV2.Declarative.Functions.ConcurrentFunction"/> and
/// <see cref="AiAgetnsWorkflowV2.Declarative.Functions.MagenticFunction"/> already use). These tests
/// verify each plugin's function actually lands in the registry and is invocable by the name a YAML
/// file's <c>functionName</c> would reference.
/// </summary>
public class PluginHostFunctionRegistryTests
{
    [Test]
    public void Registry_finds_TimePlugin_function_by_name()
    {
        var registry = new HostFunctionRegistry([new TimePlugin().AsAIFunction()]);

        registry.TryGet("GetCurrentTime", out var fn).Should().BeTrue();
        fn.Name.Should().Be("GetCurrentTime");
    }

    [Test]
    public async Task TimePlugin_function_is_invocable_through_the_registry()
    {
        var registry = new HostFunctionRegistry([new TimePlugin().AsAIFunction()]);
        registry.TryGet("GetCurrentTime", out var fn).Should().BeTrue();

        var result = await fn.InvokeAsync(new AIFunctionArguments(), CancellationToken.None);

        result.Should().NotBeNull();
    }

    [Test]
    public void Registry_finds_WeatherPlugin_function_by_name()
    {
        var registry = new HostFunctionRegistry([new WeatherPlugin().AsAIFunction()]);

        registry.TryGet("GetWeather", out var fn).Should().BeTrue();
        fn.Name.Should().Be("GetWeather");
    }

    [Test]
    public async Task WeatherPlugin_function_is_invocable_through_the_registry()
    {
        var registry = new HostFunctionRegistry([new WeatherPlugin().AsAIFunction()]);
        registry.TryGet("GetWeather", out var fn).Should().BeTrue();

        var result = await fn.InvokeAsync(
            new AIFunctionArguments(new Dictionary<string, object?> { ["city"] = "Berlin" }),
            CancellationToken.None);

        result?.ToString().Should().Contain("Berlin");
    }

    [Test]
    public void Registry_finds_SerperSearchPlugin_function_under_google_search()
    {
        var plugin = new SerperSearchPlugin(
            Substitute.For<IHttpClientFactory>(),
            Options.Create(new SerperConfiguration()),
            NullLogger<SerperSearchPlugin>.Instance);

        var registry = new HostFunctionRegistry([plugin.AsAIFunction()]);

        registry.TryGet("google_search", out var fn).Should().BeTrue();
        fn.Name.Should().Be("google_search");
    }

    [Test]
    public void Registry_accepts_all_three_plugin_functions_together_without_name_collisions()
    {
        var serper = new SerperSearchPlugin(
            Substitute.For<IHttpClientFactory>(),
            Options.Create(new SerperConfiguration()),
            NullLogger<SerperSearchPlugin>.Instance);

        var registry = new HostFunctionRegistry(
        [
            new TimePlugin().AsAIFunction(),
            new WeatherPlugin().AsAIFunction(),
            serper.AsAIFunction(),
        ]);

        registry.Functions.Should().HaveCount(3);
        registry.TryGet("GetCurrentTime", out _).Should().BeTrue();
        registry.TryGet("GetWeather", out _).Should().BeTrue();
        registry.TryGet("google_search", out _).Should().BeTrue();
    }
}
