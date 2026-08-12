using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.Logging;
using SystemIncidentMonitor.App.ViewModels;
using SystemIncidentMonitor.App.ViewModels.Pages;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using Xunit;

namespace SystemIncidentMonitor.App.Tests.Hosting;

public sealed class AppHostTests
{
    [Fact]
    public async Task DefaultHostRegistersProductionWindowsCollectors()
    {
        string testDirectory = Path.Combine(
            Path.GetTempPath(),
            "SystemIncidentMonitor.Tests",
            Guid.NewGuid().ToString("N"));
        IHost host = AppHost.Build(
            [],
            testDirectory,
            Path.Combine(testDirectory, "data", "events.db"));

        try
        {
            ICollectorSupervisor supervisor =
                host.Services.GetRequiredService<ICollectorSupervisor>();
            ApplicationFeatureState featureState =
                host.Services.GetRequiredService<
                    ApplicationFeatureState>();
            MainWindowViewModel mainWindow =
                host.Services.GetRequiredService<
                    MainWindowViewModel>();
            TimelinePageViewModel timeline =
                host.Services.GetRequiredService<
                    TimelinePageViewModel>();
            DocumentationPageViewModel documentation =
                host.Services.GetRequiredService<
                    DocumentationPageViewModel>();
            ConfigurationPageViewModel configuration =
                host.Services.GetRequiredService<
                    ConfigurationPageViewModel>();

            Assert.Equal(
                [
                    "windows-device-notifications",
                    "windows-event-log.application",
                    "windows-event-log.driver-frameworks-user-mode",
                    "windows-event-log.system",
                    "windows-processes",
                ],
                supervisor.CollectorIds.Order(
                    StringComparer.Ordinal));
            Assert.True(featureState.DeviceCollectorEnabled);
            Assert.True(featureState.EventLogCollectorEnabled);
            Assert.True(featureState.ProcessCollectorEnabled);
            Assert.False(featureState.SyntheticCollectorEnabled);
            Assert.Equal(
                "System monitoring active",
                featureState.MonitoringStatus);
            Assert.Equal(
                featureState.MonitoringStatus,
                mainWindow.MonitoringStatus);
            Assert.Contains(
                "Windows device changes",
                timeline.TimelineNotice,
                StringComparison.Ordinal);
            Assert.True(
                Assert.Single(
                        mainWindow.NavigationItems,
                        item => item.Id == "configuration")
                    .IsAvailable);
            Assert.Contains(
                documentation.Sections,
                section =>
                    section.StatusLabel ==
                    "Event Log monitoring available");
            Assert.Contains(
                documentation.Sections,
                section =>
                    section.StatusLabel ==
                    "Process monitoring available");

            configuration.NewExecutableName = "notepad";
            configuration.AddProcessCommand.Execute(parameter: null);
            Assert.Equal(
                ["notepad.exe"],
                configuration.WatchedProcesses);
            configuration.RemoveProcessCommand.Execute("notepad.exe");
            Assert.Empty(configuration.WatchedProcesses);
        }
        finally
        {
            await DisposeHostAsync(host);
            DeleteTestDirectory(testDirectory);
        }
    }

    [Fact]
    public async Task HostStartsStopsAndWritesInternalLifecycleLog()
    {
        CancellationToken cancellationToken =
            TestContext.Current.CancellationToken;
        string testDirectory = Path.Combine(
            Path.GetTempPath(),
            "SystemIncidentMonitor.Tests",
            Guid.NewGuid().ToString("N"));
        string databasePath = Path.Combine(
            testDirectory,
            "data",
            "events.db");

        IHost host = AppHost.Build(
            [],
            testDirectory,
            databasePath,
            syntheticCollectorOptions:
                new SyntheticCollectorOptions(
                    TimeSpan.FromMilliseconds(10),
                    eventsPerInterval: 5),
            liveTimelineOptions:
                new LiveTimelineOptions(
                    feedCapacity: 100,
                    visibleCapacity: 50,
                    readBatchSize: 10),
            enableSyntheticCollector: true,
            enableDeviceCollector: false,
            enableEventLogCollectors: false,
            enableProcessCollector: false);

        try
        {
            await host.StartAsync(cancellationToken);

            MainWindowViewModel viewModel =
                host.Services.GetRequiredService<MainWindowViewModel>();

            Assert.Equal("System Incident Monitor", viewModel.ApplicationName);
            Assert.Equal(
                "Synthetic demo active",
                viewModel.MonitoringStatus);
            Assert.NotNull(
                host.Services.GetRequiredService<
                    IDiagnosticEventNormalizer>());
            IEventPipeline pipeline =
                host.Services.GetRequiredService<IEventPipeline>();
            ICollectorSupervisor supervisor =
                host.Services.GetRequiredService<ICollectorSupervisor>();
            ICollectorHealthService collectorHealth =
                host.Services.GetRequiredService<
                    ICollectorHealthService>();
            IDiagnosticPersistenceHealthService persistenceHealth =
                host.Services.GetRequiredService<
                    IDiagnosticPersistenceHealthService>();

            EventPipelineHealthSnapshot pipelineHealth =
                pipeline.GetHealthSnapshot();

            Assert.Equal(
                EventPipelineStatus.Running,
                pipelineHealth.Status);
            EventSinkHealthSnapshot persistenceSink = Assert.Single(
                pipelineHealth.Sinks.Values,
                sink => sink.SinkId == "sqlite-storage");
            Assert.Equal("sqlite-storage", persistenceSink.SinkId);
            Assert.Equal(
                DiagnosticEventSinkFullMode.Wait,
                persistenceSink.FullMode);
            Assert.Equal(8_192, persistenceSink.Capacity);
            EventSinkHealthSnapshot timelineSink = Assert.Single(
                pipelineHealth.Sinks.Values,
                sink => sink.SinkId == "live-timeline");
            Assert.Equal(
                DiagnosticEventSinkFullMode.DropOldest,
                timelineSink.FullMode);
            Assert.True(supervisor.IsRunning);
            Assert.Equal(
                "synthetic-demo",
                Assert.Single(supervisor.CollectorIds));
            CollectorHealthSnapshot collectorSnapshot =
                collectorHealth.GetSnapshot();

            while (Assert.Single(
                       collectorSnapshot.Collectors).LastEventUtc is null)
            {
                collectorSnapshot = await collectorHealth
                    .WaitForChangeAsync(
                        collectorSnapshot.Revision,
                        cancellationToken);
            }
            Assert.Equal(
                PersistenceMode.Sqlite,
                persistenceHealth.GetSnapshot().Mode);
            Assert.True(
                persistenceHealth.GetSnapshot().IsInitialized);
            Assert.True(File.Exists(databasePath));

            NavigationItemViewModel documentationNavigation =
                Assert.Single(
                    viewModel.NavigationItems,
                    item => item.Id == "documentation");
            NavigationItemViewModel timelineNavigation =
                Assert.Single(
                    viewModel.NavigationItems,
                    item => item.Id == "timeline");

            Assert.True(
                viewModel.NavigateCommand.CanExecute(
                    documentationNavigation));
            Assert.True(
                viewModel.NavigateCommand.CanExecute(
                    timelineNavigation));

            viewModel.NavigateCommand.Execute(timelineNavigation);

            TimelinePageViewModel timeline =
                Assert.IsType<TimelinePageViewModel>(
                    viewModel.CurrentPage);
            Assert.True(timelineNavigation.IsSelected);
            Assert.Contains(
                "synthetic",
                timeline.TimelineNotice,
                StringComparison.OrdinalIgnoreCase);

            viewModel.NavigateCommand.Execute(documentationNavigation);

            DocumentationPageViewModel documentation =
                Assert.IsType<DocumentationPageViewModel>(
                    viewModel.CurrentPage);
            Assert.True(documentationNavigation.IsSelected);
            Assert.True(documentation.Sections.Count >= 6);
            Assert.Contains(
                documentation.Sections,
                section => section.Title == "Privacy and safety");

            await host.StopAsync(cancellationToken);

            Assert.Equal(
                EventPipelineStatus.Stopped,
                pipeline.GetHealthSnapshot().Status);
            Assert.False(supervisor.IsRunning);
            IReadOnlyList<DiagnosticEvent> storedEvents =
                await MaterializeAsync(
                    host.Services
                        .GetRequiredService<
                            IDiagnosticEventQueryService>()
                        .QueryAsync(
                            new DiagnosticEventQuery(
                                collectorIds: ["synthetic-demo"]),
                            cancellationToken));
            Assert.NotEmpty(storedEvents);
            Assert.All(
                storedEvents,
                diagnosticEvent =>
                    Assert.StartsWith(
                        "[Synthetic]",
                        diagnosticEvent.Summary));

            LocalFileLoggerProvider fileLogger =
                host.Services.GetRequiredService<LocalFileLoggerProvider>();
            await fileLogger.FlushAsync(cancellationToken);

            string logFile = Assert.Single(
                Directory.EnumerateFiles(
                    testDirectory,
                    "internal-*.log",
                    SearchOption.TopDirectoryOnly));
            string logContents = await File.ReadAllTextAsync(
                logFile,
                cancellationToken);

            Assert.Contains("Application host started.", logContents);
            Assert.Contains("Application host stopping.", logContents);
        }
        finally
        {
            await host.Services
                .GetRequiredService<LocalFileLoggerProvider>()
                .FlushAsync(CancellationToken.None);
            await DisposeHostAsync(host);
            DeleteTestDirectory(testDirectory);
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

    private static async Task DisposeHostAsync(IHost host)
    {
        if (host is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else
        {
            host.Dispose();
        }
    }

    private static void DeleteTestDirectory(string testDirectory)
    {
        string expectedParent = Path.Combine(
            Path.GetTempPath(),
            "SystemIncidentMonitor.Tests");
        string resolvedDirectory = Path.GetFullPath(testDirectory);
        string resolvedParent = Path.GetFullPath(expectedParent);

        if (resolvedDirectory.StartsWith(
                resolvedParent + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(resolvedDirectory))
        {
            Directory.Delete(resolvedDirectory, recursive: true);
        }
    }
}
