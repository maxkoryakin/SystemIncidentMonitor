using System.Globalization;
using SystemIncidentMonitor.Application.Services;
using Xunit;

namespace SystemIncidentMonitor.Application.Tests.Services;

public sealed class ApplicationFoundationServiceTests
{
    [Fact]
    public void EventIdGeneratorCreatesDistinctVersion7Ids()
    {
        var generator = new Version7EventIdGenerator();

        Guid first = generator.NewEventId();
        Guid second = generator.NewEventId();

        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(first, second);
        Assert.Equal(
            '7',
            first.ToString("D", CultureInfo.InvariantCulture)[14]);
        Assert.Equal(
            '7',
            second.ToString("D", CultureInfo.InvariantCulture)[14]);
    }

    [Fact]
    public void SystemClockConvertsUtcWithoutChangingTheInstant()
    {
        var clock = new SystemClock();
        DateTimeOffset utc = clock.UtcNow;
        DateTimeOffset local = clock.ToLocalTime(utc);

        Assert.Equal(TimeSpan.Zero, utc.Offset);
        Assert.Equal(utc.UtcDateTime, local.UtcDateTime);
    }
}
