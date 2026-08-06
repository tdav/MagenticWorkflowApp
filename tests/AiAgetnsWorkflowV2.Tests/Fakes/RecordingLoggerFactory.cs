using Microsoft.Extensions.Logging;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>
/// Test double for <see cref="ILoggerFactory"/> that records every log entry from every logger it
/// creates. Mirrors the shape of AiAgetnsWorkflow.Tests' RecordingLogger&lt;T&gt;, adapted to a
/// factory because <c>AgentCatalog</c> depends on <see cref="ILoggerFactory"/> rather than
/// <see cref="ILogger{TCategoryName}"/> directly.
/// </summary>
public sealed class RecordingLoggerFactory : ILoggerFactory
{
    private readonly List<RecordedLogEntry> entries = [];

    public IReadOnlyList<RecordedLogEntry> Entries => this.entries;

    public ILogger CreateLogger(string categoryName) => new RecordingLogger(this.entries);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private sealed class RecordingLogger(List<RecordedLogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Add(new RecordedLogEntry(logLevel, formatter(state, exception), exception));
        }
    }
}

public sealed record RecordedLogEntry(LogLevel Level, string Message, Exception? Exception);
