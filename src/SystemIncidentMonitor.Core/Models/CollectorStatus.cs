namespace SystemIncidentMonitor.Core.Models;

public enum CollectorStatus
{
    Stopped = 0,
    Starting = 1,
    Running = 2,
    Degraded = 3,
    Retrying = 4,
    Stopping = 5,
    Failed = 6,
}
