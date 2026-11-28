namespace AutoGameKit.Editor.Services.Models;

/// <summary>One line of the run log.</summary>
public sealed record LogEntry(DateTimeOffset Time, string Level, string Message)
{
    public override string ToString() => $"{Time.ToLocalTime():HH:mm:ss.fff} [{Level}] {Message}";
}
