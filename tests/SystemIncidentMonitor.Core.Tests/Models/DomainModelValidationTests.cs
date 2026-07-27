using System.Globalization;
using SystemIncidentMonitor.Core.Models;
using Xunit;

namespace SystemIncidentMonitor.Core.Tests.Models;

public sealed class DomainModelValidationTests
{
    [Fact]
    public void IncidentNormalizesTimesAndCopiesEventIds()
    {
        var eventIds = new List<Guid> { Guid.NewGuid() };
        DateTimeOffset marker = ParseTime(
            "2026-07-27T12:00:00.000-04:00");

        var incident = new DiagnosticIncident(
            Guid.NewGuid(),
            " USB interruption ",
            marker,
            marker.AddMinutes(-2),
            marker.AddMinutes(1),
            IncidentStatus.Complete,
            eventIds);

        eventIds.Clear();

        Assert.Equal("USB interruption", incident.Description);
        Assert.Equal(TimeSpan.Zero, incident.MarkerTimestampUtc.Offset);
        Assert.Single(incident.EventIds);
    }

    [Fact]
    public void IncidentRejectsMarkerOutsideItsWindow()
    {
        DateTimeOffset marker = DateTimeOffset.UtcNow;

        Assert.Throws<ArgumentException>(
            () => new DiagnosticIncident(
                Guid.NewGuid(),
                string.Empty,
                marker,
                marker.AddSeconds(1),
                marker.AddMinutes(1),
                IncidentStatus.PendingPostWindow));
    }

    [Fact]
    public void CorrelationRequiresContributingEventsAndPositiveWindow()
    {
        Assert.Throws<ArgumentException>(
            () => new CorrelationResult(
                Guid.NewGuid(),
                "device-returned",
                CorrelationConfidence.Medium,
                [],
                "Related device observations were found.",
                TimeSpan.FromSeconds(30)));

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new CorrelationResult(
                Guid.NewGuid(),
                "device-returned",
                CorrelationConfidence.Medium,
                [Guid.NewGuid()],
                "Related device observations were found.",
                TimeSpan.Zero));
    }

    [Fact]
    public void CollectorHealthRejectsNegativeCountersAndUsesUtc()
    {
        DateTimeOffset changed = ParseTime(
            "2026-07-27T12:00:00.000-04:00");
        var health = new CollectorHealth(
            "fake-collector",
            CollectorStatus.Running,
            changed,
            requiresAdministrator: false);

        Assert.Equal(TimeSpan.Zero, health.StatusChangedUtc.Offset);
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new CollectorHealth(
                "fake-collector",
                CollectorStatus.Retrying,
                changed,
                requiresAdministrator: false,
                retryAttempt: -1));
    }

    private static DateTimeOffset ParseTime(string value) =>
        DateTimeOffset.Parse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
}
