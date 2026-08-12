namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public interface IWindowsEventLogSubscriptionFactory
{
    IWindowsEventLogSubscription Create(
        EventLogSubscriptionDefinition definition);
}
