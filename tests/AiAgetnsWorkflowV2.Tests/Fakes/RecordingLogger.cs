using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>
/// Ported from MagenticWorkflowApp.Tests.TestDoubles.RecordingLogger&lt;T&gt; (V1), renamed entry type
/// to <see cref="AgentLogEntry"/> to avoid clashing with <see cref="RecordedLogEntry"/> (already
/// declared by <see cref="RecordingLoggerFactory"/>, which only keeps the formatted message).
/// AgentActivityLoggerTests needs an <see cref="ILogger{TCategoryName}"/> directly — AgentActivityLogger's
/// constructor takes one — and asserts against both the raw template (<see cref="AgentLogEntry.Message"/>)
/// and the substituted text (<see cref="AgentLogEntry.FormattedMessage"/>).
/// </summary>
public sealed class RecordingLogger<T> : ILogger<T>
{
    private readonly List<AgentLogEntry> entries = new();
    private readonly object syncRoot = new();

    public IReadOnlyList<AgentLogEntry> Entries
    {
        get { lock (this.syncRoot) { return this.entries.ToList(); } }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var formatted = formatter(state, exception);
        var message = state?.ToString() ?? string.Empty;
        lock (this.syncRoot)
        {
            this.entries.Add(new AgentLogEntry(logLevel, message, formatted, exception));
        }
    }
}

public sealed record AgentLogEntry(
    LogLevel Level,
    string Message,
    string FormattedMessage,
    Exception? Exception);
