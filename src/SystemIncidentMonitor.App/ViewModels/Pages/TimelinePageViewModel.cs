using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.Services;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class TimelinePageViewModel :
    INotifyPropertyChanged,
    IHostedService,
    IAsyncDisposable
{
    private static readonly Action<ILogger, string, Exception?>
        TimelineWorkerFailed = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(400, nameof(TimelineWorkerFailed)),
            "The live timeline worker failed with {ExceptionType}.");

    private readonly object _querySync = new();
    private readonly object _pauseSync = new();
    private readonly LiveTimelineOptions _options;
    private readonly ILiveEventFeed _feed;
    private readonly IDiagnosticEventQueryService _queryService;
    private readonly ICollectorHealthService _collectorHealth;
    private readonly IDiagnosticPersistenceHealthService _persistenceHealth;
    private readonly IEventPipeline _pipeline;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<TimelinePageViewModel> _logger;
    private readonly ObservableCollection<TimelineEventViewModel> _events =
        [];
    private readonly ObservableCollection<CollectorHealthItemViewModel>
        _collectors = [];
    private readonly HashSet<Guid> _displayedEventIds = [];
    private readonly SemaphoreSlim _reloadGate = new(1, 1);
    private CancellationTokenSource? _runCancellation;
    private CancellationTokenSource? _queryCancellation;
    private TaskCompletionSource<bool> _resumeSignal =
        CreateCompletedSignal();
    private Task? _workerTask;
    private Task _reloadTask = Task.CompletedTask;
    private TimelineEventViewModel? _selectedEvent;
    private string _searchText = string.Empty;
    private string _selectedSort = "Newest first";
    private string _statusText = "Preparing the live timeline...";
    private string _storageStatus = "Storage status unavailable";
    private volatile bool _isPaused;
    private bool _isLoading;
    private bool _suppressFilterReload;
    private int _isReloading;
    private int _started;
    private long _feedRevision;
    private long _missedFeedEvents;
    private long _displayLossCount;
    private bool _disposed;

    public TimelinePageViewModel(
        LiveTimelineOptions options,
        ILiveEventFeed feed,
        IDiagnosticEventQueryService queryService,
        ICollectorHealthService collectorHealth,
        IDiagnosticPersistenceHealthService persistenceHealth,
        IEventPipeline pipeline,
        IUiDispatcher dispatcher,
        ILogger<TimelinePageViewModel> logger,
        ApplicationFeatureState featureState)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(queryService);
        ArgumentNullException.ThrowIfNull(collectorHealth);
        ArgumentNullException.ThrowIfNull(persistenceHealth);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(featureState);

        _options = options;
        _feed = feed;
        _queryService = queryService;
        _collectorHealth = collectorHealth;
        _persistenceHealth = persistenceHealth;
        _pipeline = pipeline;
        _dispatcher = dispatcher;
        _logger = logger;
        Title = "Live timeline";
        TimelineLabel = featureState.TimelineLabel;
        TimelineNotice = featureState.TimelineNotice;
        ActiveEventDescription = featureState.ProcessCollectorEnabled
            ? "newest configured Windows observations update in bounded batches"
            : featureState.EventLogCollectorEnabled
            ? "newest Windows observations update in bounded batches"
            : featureState.DeviceCollectorEnabled
            ? "newest observed events update in bounded batches"
            : featureState.SyntheticCollectorEnabled
                ? "newest synthetic events update in bounded batches"
                : "stored events are shown in bounded batches";

        Events = new ReadOnlyObservableCollection<TimelineEventViewModel>(
            _events);
        Collectors =
            new ReadOnlyObservableCollection<CollectorHealthItemViewModel>(
                _collectors);
        SortOptions = new ReadOnlyCollection<string>(
            ["Newest first", "Oldest first"]);
        CategoryFilters =
            CreateFilterOptions<EventCategory>(
                EventCategory.Unknown);
        SeverityFilters =
            CreateFilterOptions<DiagnosticSeverity>(
                DiagnosticSeverity.Unknown);

        foreach (TimelineFilterOption<EventCategory> option in
                 CategoryFilters)
        {
            option.SelectionChanged += OnFilterSelectionChanged;
        }

        foreach (TimelineFilterOption<DiagnosticSeverity> option in
                 SeverityFilters)
        {
            option.SelectionChanged += OnFilterSelectionChanged;
        }

        TogglePauseCommand = new DelegateCommand(
            _ => IsPaused = !IsPaused);
        SearchCommand = new DelegateCommand(
            _ => RequestReload());
        RefreshCommand = new DelegateCommand(
            _ => RequestReload());
        ResetFiltersCommand = new DelegateCommand(
            _ => ResetFilters());
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; }

    public string TimelineLabel { get; }

    public string TimelineNotice { get; }

    public string ActiveEventDescription { get; }

    public ReadOnlyObservableCollection<TimelineEventViewModel> Events
    {
        get;
    }

    public ReadOnlyObservableCollection<CollectorHealthItemViewModel>
        Collectors
    {
        get;
    }

    public IReadOnlyList<string> SortOptions { get; }

    public IReadOnlyList<TimelineFilterOption<EventCategory>>
        CategoryFilters
    {
        get;
    }

    public IReadOnlyList<TimelineFilterOption<DiagnosticSeverity>>
        SeverityFilters
    {
        get;
    }

    public ICommand TogglePauseCommand { get; }

    public ICommand SearchCommand { get; }

    public ICommand RefreshCommand { get; }

    public ICommand ResetFiltersCommand { get; }

    public TimelineEventViewModel? SelectedEvent
    {
        get => _selectedEvent;
        set
        {
            if (ReferenceEquals(_selectedEvent, value))
            {
                return;
            }

            _selectedEvent = value;
            OnPropertyChanged();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            string normalized = value ?? string.Empty;

            if (_searchText == normalized)
            {
                return;
            }

            _searchText = normalized;
            OnPropertyChanged();
        }
    }

    public string SelectedSort
    {
        get => _selectedSort;
        set
        {
            if (string.IsNullOrWhiteSpace(value) ||
                _selectedSort == value)
            {
                return;
            }

            _selectedSort = value;
            OnPropertyChanged();
            RequestReload();
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (_isPaused == value)
            {
                return;
            }

            lock (_pauseSync)
            {
                _isPaused = value;

                if (value)
                {
                    _resumeSignal =
                        new TaskCompletionSource<bool>(
                            TaskCreationOptions
                                .RunContinuationsAsynchronously);
                }
                else
                {
                    _resumeSignal.TrySetResult(true);
                }
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(PauseButtonText));
            UpdateStatusText();

            if (!value)
            {
                RequestReload();
            }
        }
    }

    public string PauseButtonText =>
        IsPaused ? "Resume display" : "Pause display";

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (_isLoading == value)
            {
                return;
            }

            _isLoading = value;
            OnPropertyChanged();
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (_statusText == value)
            {
                return;
            }

            _statusText = value;
            OnPropertyChanged();
        }
    }

    public string StorageStatus
    {
        get => _storageStatus;
        private set
        {
            if (_storageStatus == value)
            {
                return;
            }

            _storageStatus = value;
            OnPropertyChanged();
        }
    }

    public long DisplayLossCount
    {
        get => _displayLossCount;
        private set
        {
            if (_displayLossCount == value)
            {
                return;
            }

            _displayLossCount = value;
            OnPropertyChanged();
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return Task.CompletedTask;
        }

        _runCancellation = new CancellationTokenSource();
        _workerTask = RunCoordinatorAsync(
            _runCancellation.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
        {
            return;
        }

        _runCancellation?.Cancel();

        lock (_querySync)
        {
            _queryCancellation?.Cancel();
        }

        lock (_pauseSync)
        {
            _resumeSignal.TrySetResult(true);
        }

        Task? workerTask = _workerTask;
        Task reloadTask;

        lock (_querySync)
        {
            reloadTask = _reloadTask;
        }

        if (workerTask is not null)
        {
            await Task.WhenAll(workerTask, reloadTask)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public Task ReloadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return ReloadSafelyAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(5));

        try
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _runCancellation?.Dispose();

        lock (_querySync)
        {
            _queryCancellation?.Dispose();
            _queryCancellation = null;
        }

        _reloadGate.Dispose();
    }

    private async Task RunCoordinatorAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await ReloadSafelyAsync(cancellationToken)
                .ConfigureAwait(false);
            await Task.WhenAll(
                    RunLiveFeedAsync(cancellationToken),
                    RunHealthAsync(cancellationToken))
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            TimelineWorkerFailed(
                _logger,
                exception.GetType().Name,
                null);
            await _dispatcher
                .InvokeAsync(
                    () =>
                    {
                        StatusText =
                            "The timeline worker stopped. Refresh or restart the application.";
                    },
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task RunLiveFeedAsync(
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await WaitUntilResumedAsync(cancellationToken)
                .ConfigureAwait(false);

            if (Volatile.Read(ref _isReloading) == 1)
            {
                await Task.Delay(
                        TimeSpan.FromMilliseconds(25),
                        cancellationToken)
                    .ConfigureAwait(false);
                continue;
            }

            await _feed
                .WaitForChangeAsync(
                    _feedRevision,
                    cancellationToken)
                .ConfigureAwait(false);

            if (IsPaused)
            {
                continue;
            }

            LiveEventFeedSnapshot snapshot = _feed.ReadAfter(
                _feedRevision,
                _options.ReadBatchSize);
            _feedRevision = snapshot.ReadThroughRevision;
            _missedFeedEvents = checked(
                _missedFeedEvents +
                snapshot.MissedEventCount);

            if (snapshot.Events.Count > 0)
            {
                DiagnosticEvent[] matching = snapshot.Events
                    .Where(MatchesCurrentFilter)
                    .ToArray();

                if (matching.Length > 0)
                {
                    await _dispatcher
                        .InvokeAsync(
                            () => AddLiveEvents(matching),
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await UpdateDisplayLossAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task RunHealthAsync(
        CancellationToken cancellationToken)
    {
        CollectorHealthSnapshot snapshot =
            _collectorHealth.GetSnapshot();

        while (!cancellationToken.IsCancellationRequested)
        {
            await ApplyHealthAsync(snapshot, cancellationToken)
                .ConfigureAwait(false);
            snapshot = await _collectorHealth
                .WaitForChangeAsync(
                    snapshot.Revision,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task ApplyHealthAsync(
        CollectorHealthSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        DiagnosticPersistenceHealth persistence =
            _persistenceHealth.GetSnapshot();

        await _dispatcher
            .InvokeAsync(
                () =>
                {
                    _collectors.Clear();

                    foreach (CollectorHealth health in
                             snapshot.Collectors)
                    {
                        _collectors.Add(
                            new CollectorHealthItemViewModel(health));
                    }

                    StorageStatus = persistence.Mode ==
                                    PersistenceMode.Sqlite
                        ? "SQLite storage active"
                        : persistence.LastErrorCode is null
                            ? "Session-only storage selected"
                            : $"Session-only fallback: {persistence.LastErrorCode}";
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ReloadSafelyAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            await ReloadCoreAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            TimelineWorkerFailed(
                _logger,
                exception.GetType().Name,
                null);
            await _dispatcher
                .InvokeAsync(
                    () =>
                    {
                        IsLoading = false;
                        StatusText =
                            "The stored timeline could not be loaded.";
                    },
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    private async Task ReloadCoreAsync(
        CancellationToken cancellationToken)
    {
        await _reloadGate
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
        Interlocked.Exchange(ref _isReloading, 1);

        try
        {
            await _dispatcher
                .InvokeAsync(
                    () => IsLoading = true,
                    cancellationToken)
                .ConfigureAwait(false);

            DiagnosticEvent[] queryResults;

            if (HasEmptyFilter())
            {
                queryResults = [];
            }
            else
            {
                DiagnosticEventQuery query = CreateQuery();
                var results = new List<DiagnosticEvent>(
                    _options.VisibleCapacity);

                await foreach (DiagnosticEvent diagnosticEvent in
                               _queryService
                                   .QueryAsync(
                                       query,
                                       cancellationToken)
                                   .WithCancellation(
                                       cancellationToken)
                                   .ConfigureAwait(false))
                {
                    results.Add(diagnosticEvent);
                }

                queryResults = results.ToArray();
            }

            await _dispatcher
                .InvokeAsync(
                    ClearDisplayedEvents,
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (DiagnosticEvent[] batch in queryResults.Chunk(
                         _options.ReadBatchSize))
            {
                await _dispatcher
                    .InvokeAsync(
                        () => AddReloadedEvents(batch),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await _dispatcher
                .InvokeAsync(
                    () =>
                    {
                        IsLoading = false;
                        UpdateStatusText();
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _isReloading, 0);
            _reloadGate.Release();
        }
    }

    private DiagnosticEventQuery CreateQuery()
    {
        EventCategory[] categories = CategoryFilters
            .Where(option => option.IsSelected)
            .Select(option => option.Value)
            .ToArray();
        DiagnosticSeverity[] severities = SeverityFilters
            .Where(option => option.IsSelected)
            .Select(option => option.Value)
            .ToArray();

        return new DiagnosticEventQuery(
            categories: categories,
            severities: severities,
            searchText: SearchText,
            limit: _options.VisibleCapacity,
            newestFirst:
                SelectedSort == "Newest first");
    }

    private bool MatchesCurrentFilter(
        DiagnosticEvent diagnosticEvent)
    {
        if (!CategoryFilters.Any(
                option =>
                    option.IsSelected &&
                    option.Value.Equals(
                        diagnosticEvent.Category)))
        {
            return false;
        }

        if (!SeverityFilters.Any(
                option =>
                    option.IsSelected &&
                    option.Value.Equals(
                        diagnosticEvent.Severity)))
        {
            return false;
        }

        string searchText = SearchText.Trim();

        return searchText.Length == 0 ||
               Contains(diagnosticEvent.EventType, searchText) ||
               Contains(diagnosticEvent.Source, searchText) ||
               Contains(diagnosticEvent.Summary, searchText) ||
               Contains(
                   diagnosticEvent.DetailedDescription,
                   searchText);
    }

    private void AddLiveEvents(
        IReadOnlyList<DiagnosticEvent> events)
    {
        foreach (DiagnosticEvent diagnosticEvent in events)
        {
            if (!_displayedEventIds.Add(
                    diagnosticEvent.EventId))
            {
                continue;
            }

            var viewModel =
                new TimelineEventViewModel(diagnosticEvent);

            if (SelectedSort == "Newest first")
            {
                _events.Insert(0, viewModel);
            }
            else
            {
                _events.Add(viewModel);
            }

            TrimVisibleEvents();
        }

        UpdateStatusText();
    }

    private void AddReloadedEvents(
        IReadOnlyList<DiagnosticEvent> events)
    {
        foreach (DiagnosticEvent diagnosticEvent in events)
        {
            if (_displayedEventIds.Add(
                    diagnosticEvent.EventId))
            {
                _events.Add(
                    new TimelineEventViewModel(
                        diagnosticEvent));
            }
        }

        TrimVisibleEvents();
    }

    private void TrimVisibleEvents()
    {
        while (_events.Count > _options.VisibleCapacity)
        {
            int removalIndex = SelectedSort == "Newest first"
                ? _events.Count - 1
                : 0;
            TimelineEventViewModel removed =
                _events[removalIndex];
            _events.RemoveAt(removalIndex);
            _displayedEventIds.Remove(removed.EventId);
        }
    }

    private void ClearDisplayedEvents()
    {
        _events.Clear();
        _displayedEventIds.Clear();
        SelectedEvent = null;
    }

    private async Task UpdateDisplayLossAsync(
        CancellationToken cancellationToken)
    {
        EventPipelineHealthSnapshot health =
            _pipeline.GetHealthSnapshot();
        long sinkDropped = health.Sinks.TryGetValue(
            "live-timeline",
            out EventSinkHealthSnapshot? sink)
            ? sink.DroppedEventCount
            : 0;
        long lossCount = checked(
            _missedFeedEvents + sinkDropped);

        await _dispatcher
            .InvokeAsync(
                () => DisplayLossCount = lossCount,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private Task<bool> WaitUntilResumedAsync(
        CancellationToken cancellationToken)
    {
        lock (_pauseSync)
        {
            return _resumeSignal.Task.WaitAsync(
                cancellationToken);
        }
    }

    private void RequestReload()
    {
        if (_suppressFilterReload ||
            Volatile.Read(ref _started) == 0)
        {
            return;
        }

        CancellationToken runToken =
            _runCancellation?.Token ?? CancellationToken.None;
        CancellationTokenSource queryCancellation;

        lock (_querySync)
        {
            _queryCancellation?.Cancel();
            _queryCancellation?.Dispose();
            _queryCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(
                    runToken);
            queryCancellation = _queryCancellation;
            _reloadTask = ReloadSafelyAsync(
                queryCancellation.Token);
        }
    }

    private void ResetFilters()
    {
        _suppressFilterReload = true;

        try
        {
            SearchText = string.Empty;

            foreach (TimelineFilterOption<EventCategory> option in
                     CategoryFilters)
            {
                option.IsSelected = true;
            }

            foreach (TimelineFilterOption<DiagnosticSeverity> option in
                     SeverityFilters)
            {
                option.IsSelected = true;
            }
        }
        finally
        {
            _suppressFilterReload = false;
        }

        RequestReload();
    }

    private void OnFilterSelectionChanged(
        object? sender,
        EventArgs e) =>
        RequestReload();

    private bool HasEmptyFilter() =>
        !CategoryFilters.Any(option => option.IsSelected) ||
        !SeverityFilters.Any(option => option.IsSelected);

    private void UpdateStatusText()
    {
        StatusText = IsPaused
            ? $"Display paused — {_events.Count} events remain visible while collection and storage continue."
            : $"{_events.Count} events shown; {ActiveEventDescription}.";
    }

    private static bool Contains(
        string value,
        string searchText) =>
        value.Contains(
            searchText,
            StringComparison.OrdinalIgnoreCase);

    private static ReadOnlyCollection<TimelineFilterOption<TEnum>>
        CreateFilterOptions<TEnum>(TEnum excludedValue)
        where TEnum : struct, Enum
    {
        TimelineFilterOption<TEnum>[] options = Enum
            .GetValues<TEnum>()
            .Where(value => !value.Equals(excludedValue))
            .Select(
                value =>
                    new TimelineFilterOption<TEnum>(
                        value,
                        FormatEnum(value)))
            .ToArray();
        return new ReadOnlyCollection<TimelineFilterOption<TEnum>>(
            options);
    }

    private static string FormatEnum<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        string text = value.ToString();
        var result = new System.Text.StringBuilder(text.Length + 4);

        for (int index = 0; index < text.Length; index++)
        {
            char character = text[index];

            if (index > 0 && char.IsUpper(character))
            {
                result.Append(' ');
            }

            result.Append(character);
        }

        return result.ToString();
    }

    private static TaskCompletionSource<bool>
        CreateCompletedSignal()
    {
        var signal = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        signal.SetResult(true);
        return signal;
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
