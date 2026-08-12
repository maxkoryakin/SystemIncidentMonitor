using System.Collections.Specialized;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.Logging;
using SystemIncidentMonitor.App.ViewModels.Pages;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;
using Xunit;

namespace SystemIncidentMonitor.App.Tests.ViewModels;

public sealed class TimelineVerticalSliceTests
{
    [Fact]
    public async Task PauseDoesNotStopCollectionAndPersistedFiltersReload()
    {
        await using var harness = new TimelineHostHarness(
            new SyntheticCollectorOptions(
                TimeSpan.FromMilliseconds(10),
                eventsPerInterval: 5),
            new LiveTimelineOptions(
                feedCapacity: 200,
                visibleCapacity: 60,
                readBatchSize: 10));
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await harness.Host.StartAsync(cancellationToken);
        TimelinePageViewModel timeline =
            harness.Host.Services.GetRequiredService<
                TimelinePageViewModel>();
        ILiveEventFeed feed =
            harness.Host.Services.GetRequiredService<
                ILiveEventFeed>();

        await WaitForVisibleEventsAsync(
            timeline,
            minimumCount: 5,
            cancellationToken);
        timeline.TogglePauseCommand.Execute(parameter: null);
        await WaitForFeedAdvanceAsync(
            feed,
            additionalEvents: 20,
            cancellationToken);
        int pausedVisibleCount = timeline.Events.Count;
        long pausedRevision = feed.CurrentRevision;

        await WaitForFeedRevisionAsync(
            feed,
            checked(pausedRevision + 50),
            cancellationToken);

        Assert.True(timeline.IsPaused);
        Assert.Equal(pausedVisibleCount, timeline.Events.Count);

        await harness.Host.StopAsync(cancellationToken);
        IDiagnosticEventQueryService queryService =
            harness.Host.Services.GetRequiredService<
                IDiagnosticEventQueryService>();
        IReadOnlyList<DiagnosticEvent> persisted =
            await MaterializeAsync(
                queryService.QueryAsync(
                    new DiagnosticEventQuery(
                        collectorIds: ["synthetic-demo"],
                        limit: DiagnosticEventQuery.MaximumLimit),
                    cancellationToken));

        Assert.True(persisted.Count > pausedVisibleCount);

        timeline.SearchText = "application failure";
        await timeline.ReloadAsync(cancellationToken);

        Assert.NotEmpty(timeline.Events);
        Assert.All(
            timeline.Events,
            item => Assert.Contains(
                "application failure",
                item.Summary,
                StringComparison.OrdinalIgnoreCase));

        timeline.SearchText = string.Empty;

        foreach (TimelineFilterOption<EventCategory> option in
                 timeline.CategoryFilters)
        {
            option.IsSelected =
                option.Value == EventCategory.Process;
        }

        await timeline.ReloadAsync(cancellationToken);

        Assert.NotEmpty(timeline.Events);
        Assert.All(
            timeline.Events,
            item => Assert.Equal(
                EventCategory.Process,
                item.Category));

        timeline.SelectedSort = "Oldest first";
        await timeline.ReloadAsync(cancellationToken);

        Assert.Equal(
            timeline.Events
                .OrderBy(item => item.TimestampLocal)
                .Select(item => item.EventId),
            timeline.Events.Select(item => item.EventId));
        Assert.Contains(
            "\"synthetic\": true",
            timeline.Events[0].RawPayloadText,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SustainedBurstKeepsFeedAndVisibleTimelineBounded()
    {
        await using var harness = new TimelineHostHarness(
            new SyntheticCollectorOptions(
                TimeSpan.FromMilliseconds(10),
                eventsPerInterval: 100),
            new LiveTimelineOptions(
                feedCapacity: 100,
                visibleCapacity: 50,
                readBatchSize: 10));
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        await harness.Host.StartAsync(cancellationToken);
        ILiveEventFeed feed =
            harness.Host.Services.GetRequiredService<
                ILiveEventFeed>();
        TimelinePageViewModel timeline =
            harness.Host.Services.GetRequiredService<
                TimelinePageViewModel>();

        await WaitForFeedRevisionAsync(
            feed,
            targetRevision: 1_000,
            cancellationToken);

        LiveEventFeedSnapshot snapshot = feed.ReadAfter(
            afterRevision: 0,
            maximumEventCount: 100);

        Assert.True(snapshot.MissedEventCount >= 900);
        Assert.Equal(100, snapshot.Events.Count);
        Assert.True(timeline.Events.Count <= 50);

        EventPipelineHealthSnapshot pipelineHealth =
            harness.Host.Services
                .GetRequiredService<IEventPipeline>()
                .GetHealthSnapshot();
        Assert.Equal(4_096, pipelineHealth.IngressCapacity);
        Assert.Equal(
            2_048,
            pipelineHealth.Sinks["live-timeline"].Capacity);

        await harness.Host.StopAsync(cancellationToken);
    }

    private static async Task WaitForVisibleEventsAsync(
        TimelinePageViewModel timeline,
        int minimumCount,
        CancellationToken cancellationToken)
    {
        if (timeline.Events.Count >= minimumCount)
        {
            return;
        }

        var changed = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void OnCollectionChanged(
            object? sender,
            NotifyCollectionChangedEventArgs args)
        {
            if (timeline.Events.Count >= minimumCount)
            {
                changed.TrySetResult(true);
            }
        }

        var observableEvents =
            (INotifyCollectionChanged)timeline.Events;
        observableEvents.CollectionChanged += OnCollectionChanged;

        try
        {
            if (timeline.Events.Count >= minimumCount)
            {
                return;
            }

            await changed.Task
                .WaitAsync(
                    TimeSpan.FromSeconds(10),
                    cancellationToken);
        }
        finally
        {
            observableEvents.CollectionChanged -= OnCollectionChanged;
        }
    }

    private static Task WaitForFeedAdvanceAsync(
        ILiveEventFeed feed,
        long additionalEvents,
        CancellationToken cancellationToken) =>
        WaitForFeedRevisionAsync(
            feed,
            checked(feed.CurrentRevision + additionalEvents),
            cancellationToken);

    private static async Task WaitForFeedRevisionAsync(
        ILiveEventFeed feed,
        long targetRevision,
        CancellationToken cancellationToken)
    {
        long revision = feed.CurrentRevision;

        while (revision < targetRevision)
        {
            revision = await feed
                .WaitForChangeAsync(
                    revision,
                    cancellationToken)
                .AsTask()
                .WaitAsync(
                    TimeSpan.FromSeconds(10),
                    cancellationToken);
        }
    }

    private static async Task<IReadOnlyList<DiagnosticEvent>>
        MaterializeAsync(
            IAsyncEnumerable<DiagnosticEvent> events)
    {
        var results = new List<DiagnosticEvent>();

        await foreach (DiagnosticEvent diagnosticEvent in events)
        {
            results.Add(diagnosticEvent);
        }

        return results;
    }

    private sealed class TimelineHostHarness : IAsyncDisposable
    {
        private readonly string _testDirectory;

        public TimelineHostHarness(
            SyntheticCollectorOptions collectorOptions,
            LiveTimelineOptions timelineOptions)
        {
            _testDirectory = Path.Combine(
                Path.GetTempPath(),
                "SystemIncidentMonitor.Tests",
                Guid.NewGuid().ToString("N"));
            Host = AppHost.Build(
                [],
                _testDirectory,
                Path.Combine(
                    _testDirectory,
                    "data",
                    "events.db"),
                syntheticCollectorOptions: collectorOptions,
                liveTimelineOptions: timelineOptions,
                enableSyntheticCollector: true,
                enableDeviceCollector: false,
                enableEventLogCollectors: false,
                enableProcessCollector: false);
        }

        public IHost Host { get; }

        public async ValueTask DisposeAsync()
        {
            await Host.Services
                .GetRequiredService<LocalFileLoggerProvider>()
                .FlushAsync(CancellationToken.None);

            if (Host is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync();
            }
            else
            {
                Host.Dispose();
            }

            DeleteTestDirectory();
        }

        private void DeleteTestDirectory()
        {
            string expectedParent = Path.GetFullPath(
                Path.Combine(
                    Path.GetTempPath(),
                    "SystemIncidentMonitor.Tests"));
            string resolvedDirectory =
                Path.GetFullPath(_testDirectory);

            if (resolvedDirectory.StartsWith(
                    expectedParent +
                    Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(resolvedDirectory))
            {
                Directory.Delete(
                    resolvedDirectory,
                    recursive: true);
            }
        }
    }
}
