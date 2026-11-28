using Microsoft.Extensions.Logging;

namespace AutoGameKit.Qdrant.Launcher;

/// <summary>Timestamped, colored console logger: a dev tool, so no logging framework is pulled in.</summary>
internal sealed class ConsoleLogger : ILogger
{
    private readonly LogLevel _minimum;
    private readonly Lock _lock = new();

    public ConsoleLogger(LogLevel minimum) => _minimum = minimum;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= _minimum;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;

        ConsoleColor color = logLevel switch
        {
            >= LogLevel.Error => ConsoleColor.Red,
            LogLevel.Warning => ConsoleColor.Yellow,
            LogLevel.Information => ConsoleColor.Gray,
            _ => ConsoleColor.DarkGray,
        };

        lock (_lock)
        {
            ConsoleColor previous = Console.ForegroundColor;
            Console.ForegroundColor = color;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {formatter(state, exception)}");
            if (exception is not null)
                Console.WriteLine(exception.Message);
            Console.ForegroundColor = previous;
        }
    }
}
