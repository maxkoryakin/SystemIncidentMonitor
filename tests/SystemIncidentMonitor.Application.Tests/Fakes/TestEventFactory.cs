using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;

namespace SystemIncidentMonitor.Application.Tests.Fakes;

internal static class TestEventFactory
{
    private static readonly DateTimeOffset BaseTimestamp =
        new(
            2026,
            7,
            27,
            16,
            0,
            0,
            TimeSpan.Zero);

    public static DiagnosticEvent Create(
        int index,
        string collectorId = "fake-collector")
    {
        DateTimeOffset timestamp =
            BaseTimestamp.AddMilliseconds(index);
        var normalizer = new DiagnosticEventNormalizer(
            new FixedClock(timestamp),
            new Version7EventIdGenerator());

        return normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = timestamp,
                CollectorId = collectorId,
                Category = EventCategory.Application,
                Severity = DiagnosticSeverity.Information,
                EventType = "fake-observation",
                Source = "Synthetic test source",
                Summary = $"Synthetic event {index}.",
            });
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } =
            utcNow.ToUniversalTime();

        public DateTimeOffset ToLocalTime(
            DateTimeOffset timestampUtc) =>
            timestampUtc.ToUniversalTime();
    }
}
