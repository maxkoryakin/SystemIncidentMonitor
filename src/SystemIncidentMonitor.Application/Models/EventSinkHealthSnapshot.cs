namespace SystemIncidentMonitor.Application.Models;

public sealed record EventSinkHealthSnapshot(
    string SinkId,
    DiagnosticEventSinkFullMode FullMode,
    int Capacity,
    int QueuedEventCount,
    long DeliveredEventCount,
    long DroppedEventCount,
    long FailedBatchCount,
    long FailedEventCount,
    string? LastErrorCode);
