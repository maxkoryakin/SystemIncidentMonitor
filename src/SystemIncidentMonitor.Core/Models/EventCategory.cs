namespace SystemIncidentMonitor.Core.Models;

public enum EventCategory
{
    Unknown = 0,
    Device = 1,
    EventLog = 2,
    Process = 3,
    Service = 4,
    Incident = 5,
    CollectorHealth = 6,
    Application = 7,
    Correlation = 8,
    Performance = 9,
    PowerSession = 10,
    Network = 11,
    Etw = 12,
    Audio = 13,
    Display = 14,
    FileSystem = 15,
    Input = 16,
    Other = 17,
}
