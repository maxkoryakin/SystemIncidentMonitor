using Microsoft.Extensions.Logging;

namespace SystemIncidentMonitor.App.Logging;

internal sealed class LocalFileLogger(
    string categoryName,
    LocalFileLoggerProvider provider) : ILogger
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull =>
        NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) =>
        logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        if (!IsEnabled(logLevel))
        {
            return;
        }

        string message = formatter(state, exception);

        if (exception is not null)
        {
            message = string.Concat(
                message,
                " Exception: ",
                exception.GetType().Name,
                ".");
        }

        provider.Enqueue(
            new LocalLogEntry(
                DateTimeOffset.UtcNow,
                logLevel,
                categoryName,
                eventId,
                message));
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
