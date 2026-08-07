using AiAgetnsWorkflowV2.Observability;

namespace AiAgetnsWorkflowV2.Tests.Fakes;

/// <summary>Ported from MagenticWorkflowApp.Tests.TestDoubles.RecordingConsoleWriter (V1) verbatim.</summary>
public sealed class RecordingConsoleWriter : IConsoleWriter
{
    private readonly System.Text.StringBuilder buffer = new();
    private readonly List<(string Text, ConsoleColor? Color)> entries = new();
    private readonly object syncRoot = new();

    public IReadOnlyList<(string Text, ConsoleColor? Color)> Entries
    {
        get { lock (this.syncRoot) { return this.entries.ToList(); } }
    }

    public string AllText
    {
        get { lock (this.syncRoot) { return this.buffer.ToString(); } }
    }

    public void Write(string text)
    {
        lock (this.syncRoot)
        {
            this.buffer.Append(text);
            this.entries.Add((text, null));
        }
    }

    public void WriteLine(string text)
    {
        lock (this.syncRoot)
        {
            this.buffer.AppendLine(text);
            this.entries.Add((text + Environment.NewLine, null));
        }
    }

    public void WriteWithColor(string text, ConsoleColor color)
    {
        lock (this.syncRoot)
        {
            this.buffer.Append(text);
            this.entries.Add((text, color));
        }
    }

    public void WriteLineWithColor(string text, ConsoleColor color)
    {
        lock (this.syncRoot)
        {
            this.buffer.AppendLine(text);
            this.entries.Add((text + Environment.NewLine, color));
        }
    }
}
