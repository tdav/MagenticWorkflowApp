using System.ComponentModel;
using Microsoft.Extensions.AI;

namespace AiAgetnsWorkflowV2.Plugins;

/// <summary>Wraps <see cref="GetCurrentTime"/> as the AIFunction registered under "GetCurrentTime".</summary>
public sealed class TimePlugin
{
    public AIFunction AsAIFunction() => AIFunctionFactory.Create(GetCurrentTime);

    [Description("Returns current UTC time.")]
    public static string GetCurrentTime()
        => DateTime.UtcNow.ToString("O");
}
