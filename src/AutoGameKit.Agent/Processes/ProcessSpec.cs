namespace AutoGameKit.Agent.Processes;

/// <summary>A command line to run once: executable, arguments (passed as an argument list, no shell quoting), stdin text, timeout.</summary>
public sealed record ProcessSpec
{
    public required string FileName { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Written to stdin (UTF-8) and then stdin is closed; null = stdin closed immediately.</summary>
    public string? StandardInput { get; init; }

    public string? WorkingDirectory { get; init; }

    public required TimeSpan Timeout { get; init; }
}

public sealed record ProcessResult
{
    public required int ExitCode { get; init; }

    public required string StandardOutput { get; init; }

    public required string StandardError { get; init; }

    /// <summary>The process was killed because it exceeded <see cref="ProcessSpec.Timeout"/>.</summary>
    public bool TimedOut { get; init; }
}
