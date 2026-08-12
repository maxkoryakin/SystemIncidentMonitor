using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.App.Logging;
using SystemIncidentMonitor.App.Services;
using SystemIncidentMonitor.App.ViewModels;
using SystemIncidentMonitor.App.ViewModels.Pages;
using SystemIncidentMonitor.App.Views;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Application.Services;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;
using SystemIncidentMonitor.Core.Services;
using SystemIncidentMonitor.Infrastructure.Persistence;
using SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;
using SystemIncidentMonitor.Infrastructure.Windows.EventLogs;
using SystemIncidentMonitor.Infrastructure.Windows.Processes;

namespace SystemIncidentMonitor.App.Hosting;

public static class AppHost
{
    public static IHost Build(
        string[]? args = null,
        string? internalLogDirectory = null,
        string? databasePath = null,
        bool startInSessionOnlyMode = false,
        SyntheticCollectorOptions? syntheticCollectorOptions = null,
        LiveTimelineOptions? liveTimelineOptions = null,
        DeviceNotificationCollectorOptions? deviceCollectorOptions = null,
        WindowsEventLogCollectorOptions? eventLogCollectorOptions = null,
        bool enableSyntheticCollector = false,
        bool enableDeviceCollector = true,
        bool enableEventLogCollectors = true,
        ProcessCollectorOptions? processCollectorOptions = null,
        WatchedProcessRegistryOptions? watchedProcessOptions = null,
        bool enableProcessCollector = true)
    {
        string logDirectory =
            internalLogDirectory ?? AppPaths.GetInternalLogDirectory();
        string eventDatabasePath =
            databasePath ?? AppPaths.GetEventDatabasePath();
        WindowsEventLogCollectorOptions eventLogOptions =
            eventLogCollectorOptions ??
            new WindowsEventLogCollectorOptions();
        bool hasEnabledEventLogCollectors =
            enableEventLogCollectors &&
            eventLogOptions.Subscriptions.Any(
                definition => definition.Enabled);

        var fileLogger = new LocalFileLoggerProvider(logDirectory);

        try
        {
            return Host.CreateDefaultBuilder(args ?? [])
                .UseContentRoot(AppContext.BaseDirectory)
                .UseDefaultServiceProvider(
                    (_, options) =>
                    {
                        options.ValidateOnBuild = true;
                        options.ValidateScopes = true;
                    })
                .ConfigureLogging(
                    logging =>
                    {
                        logging.ClearProviders();
                        logging.SetMinimumLevel(LogLevel.Information);
                        logging.AddProvider(fileLogger);
                    })
                .ConfigureServices(
                    services =>
                    {
                        services.Configure<HostOptions>(
                            options =>
                                options.ShutdownTimeout = TimeSpan.FromSeconds(5));
                        services.AddSingleton(fileLogger);
                        services.AddSingleton<IClock, SystemClock>();
                        services.AddSingleton<
                            IEventIdGenerator,
                            Version7EventIdGenerator>();
                        services.AddSingleton<
                            IDiagnosticEventNormalizer,
                            DiagnosticEventNormalizer>();
                        services.AddHostedService<ApplicationLifetimeLogger>();
                        services.AddSingleton(
                            new EventPipelineOptions());
                        services.AddSingleton(
                            new CollectorSupervisorOptions());
                        services.AddSingleton(
                            syntheticCollectorOptions ??
                            new SyntheticCollectorOptions());
                        services.AddSingleton(
                            liveTimelineOptions ??
                            new LiveTimelineOptions());
                        services.AddSingleton(
                            deviceCollectorOptions ??
                            new DeviceNotificationCollectorOptions());
                        services.AddSingleton(eventLogOptions);
                        services.AddSingleton(
                            processCollectorOptions ??
                            new ProcessCollectorOptions());
                        services.AddSingleton(
                            watchedProcessOptions ??
                            new WatchedProcessRegistryOptions());
                        services.AddSingleton(
                            new ApplicationFeatureState(
                                enableDeviceCollector,
                                hasEnabledEventLogCollectors,
                                enableProcessCollector,
                                enableSyntheticCollector));
                        services.AddSingleton<WatchedProcessRegistry>();
                        services.AddSingleton<IWatchedProcessRegistry>(
                            provider => provider.GetRequiredService<
                                WatchedProcessRegistry>());
                        services.AddSingleton<
                            IRedactionService,
                            PrivacyRedactionService>();
                        services.AddSingleton<
                            IAsyncDelay,
                            SystemAsyncDelay>();
                        services.AddSingleton(
                            new SqlitePersistenceOptions(
                                eventDatabasePath,
                                startInSessionOnlyMode));
                        services.AddSingleton<
                            SqliteDiagnosticEventStore>();
                        services.AddSingleton<
                            BoundedSessionEventStore>();
                        services.AddSingleton<
                            ResilientDiagnosticEventStore>();
                        services.AddSingleton<IDiagnosticEventStore>(
                            provider => provider.GetRequiredService<
                                ResilientDiagnosticEventStore>());
                        services.AddSingleton<IDiagnosticEventQueryService>(
                            provider => provider.GetRequiredService<
                                ResilientDiagnosticEventStore>());
                        services.AddSingleton<
                            IDiagnosticPersistenceHealthService>(
                            provider => provider.GetRequiredService<
                                ResilientDiagnosticEventStore>());
                        services.AddSingleton<
                            IDiagnosticEventSink,
                            PersistenceEventSink>();
                        services.AddSingleton<
                            LiveTimelineEventFeed>();
                        services.AddSingleton<ILiveEventFeed>(
                            provider => provider.GetRequiredService<
                                LiveTimelineEventFeed>());
                        services.AddSingleton<IDiagnosticEventSink>(
                            provider => provider.GetRequiredService<
                                LiveTimelineEventFeed>());
                        if (enableSyntheticCollector)
                        {
                            services.AddSingleton<
                                IEventCollector,
                                SyntheticEventCollector>();
                        }

                        if (enableDeviceCollector)
                        {
                            services.AddSingleton<
                                IDeviceInterfaceNotificationSource,
                                ConfigurationManagerDeviceNotificationSource>();
                            services.AddSingleton<
                                IDeviceInterfaceMetadataResolver,
                                WindowsDeviceInterfaceMetadataResolver>();
                            services.AddSingleton<
                                IEventCollector,
                                DeviceNotificationCollector>();
                        }

                        if (hasEnabledEventLogCollectors)
                        {
                            services.AddSingleton<
                                IWindowsEventLogSubscriptionFactory,
                                WindowsEventLogSubscriptionFactory>();

                            foreach (EventLogSubscriptionDefinition definition in
                                     eventLogOptions.Subscriptions.Where(
                                         definition => definition.Enabled))
                            {
                                services.AddSingleton<IEventCollector>(
                                    provider =>
                                    {
                                        IWindowsEventLogSubscriptionFactory factory =
                                            provider.GetRequiredService<
                                                IWindowsEventLogSubscriptionFactory>();
                                        return new WindowsEventLogCollector(
                                            definition,
                                            eventLogOptions,
                                            factory.Create(definition),
                                            provider.GetRequiredService<
                                                IDiagnosticEventNormalizer>(),
                                            provider.GetRequiredService<
                                                IRedactionService>(),
                                            provider.GetRequiredService<
                                                ICollectorHealthReporter>());
                                    });
                            }
                        }

                        if (enableProcessCollector)
                        {
                            services.AddSingleton<
                                IProcessObservationSource,
                                WindowsProcessObservationSource>();
                            services.AddSingleton<
                                IEventCollector,
                                ProcessCollector>();
                        }

                        services.AddSingleton<CollectorHealthStore>();
                        services.AddSingleton<ICollectorHealthService>(
                            provider => provider.GetRequiredService<
                                CollectorHealthStore>());
                        services.AddSingleton<ICollectorHealthReporter>(
                            provider => provider.GetRequiredService<
                                CollectorHealthStore>());
                        services.AddHostedService<
                            PersistenceInitializationService>();
                        services.AddSingleton<EventPipeline>();
                        services.AddSingleton<IEventPipeline>(
                            provider => provider.GetRequiredService<
                                EventPipeline>());
                        services.AddSingleton<IHostedService>(
                            provider => provider.GetRequiredService<
                                EventPipeline>());
                        services.AddSingleton<
                            IUiDispatcher,
                            WpfUiDispatcher>();
                        services.AddSingleton<TimelinePageViewModel>();
                        services.AddSingleton<IHostedService>(
                            provider => provider.GetRequiredService<
                                TimelinePageViewModel>());
                        services.AddSingleton<CollectorSupervisor>();
                        services.AddSingleton<ICollectorSupervisor>(
                            provider => provider.GetRequiredService<
                                CollectorSupervisor>());
                        services.AddSingleton<IHostedService>(
                            provider => provider.GetRequiredService<
                                CollectorSupervisor>());
                        services.AddSingleton<DashboardPageViewModel>();
                        services.AddSingleton<ConfigurationPageViewModel>();
                        services.AddSingleton<DocumentationPageViewModel>();
                        services.AddSingleton<MainWindowViewModel>();
                        services.AddSingleton<MainWindow>();
                    })
                .Build();
        }
        catch
        {
            fileLogger.Dispose();
            throw;
        }
    }
}
