using Microsoft.Extensions.Logging;

namespace SystemIncidentMonitor.App.Logging;

internal readonly record struct LocalLogEntry(
    DateTimeOffset TimestampUtc,
    LogLevel Level,
    string Category,
    EventId EventId,
    string Message);
