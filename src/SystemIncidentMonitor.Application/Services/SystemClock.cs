using SystemIncidentMonitor.Core.Contracts;

namespace SystemIncidentMonitor.Application.Services;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;

    public DateTimeOffset ToLocalTime(DateTimeOffset timestampUtc) =>
        TimeZoneInfo.ConvertTime(
            timestampUtc.ToUniversalTime(),
            TimeZoneInfo.Local);
}
