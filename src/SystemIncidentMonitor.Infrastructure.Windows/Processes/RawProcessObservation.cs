namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public sealed record RawProcessObservation(
    ProcessObservationKind Kind,
    DateTimeOffset TimestampUtc,
    string ProcessName,
    int ProcessId,
    DateTimeOffset? ProcessStartTimeUtc,
    bool ProcessStartTimeExact,
    uint? ExitCode,
    bool ExitCodeReliable,
    ProcessResponsiveness Responsiveness,
    string ObservationSource,
    string? ErrorCode = null,
    string? SanitizedError = null);
