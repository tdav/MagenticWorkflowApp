using System.ComponentModel;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Plugins;

/// <summary>Wraps <see cref="GetWeather"/> as the AIFunction registered under "GetWeather".</summary>
public sealed class WeatherPlugin
{
    public AIFunction AsAIFunction() => AIFunctionFactory.Create(GetWeather);

    [Description("Returns current weather for a city.")]
    public static string GetWeather(
        [Description("City name.")] string city)
        => $"It is sunny and 22°C in {city} (stub).";
}
