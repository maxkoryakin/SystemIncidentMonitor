namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public interface IWindowsEventLogRecord : IDisposable
{
    EventLogRecordSnapshot Capture(
        IReadOnlyList<EventLogPropertySelection> propertySelections,
        bool includeFormattedDescription);
}
