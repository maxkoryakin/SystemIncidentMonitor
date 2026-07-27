using System.Threading.Channels;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class DeviceNotificationSpikeSession :
    IAsyncDisposable
{
    private readonly INativeDeviceNotificationPrototype[] _prototypes;
    private readonly IDeviceInterfaceMetadataResolver _metadataResolver;
    private readonly IReadOnlyList<DeviceInterfaceClassDefinition>
        _interfaceClasses;
    private readonly DeviceInterfaceMetadataCache _cache;
    private readonly Channel<RawDeviceInterfaceNotification> _rawEvents;
    private CancellationTokenSource? _runCancellation;
    private Func<DeviceNotificationObservation, ValueTask>?
        _observationHandler;
    private Task? _consumerTask;
    private int _started;
    private bool _disposed;
    private long _rejectedRawEvents;

    public DeviceNotificationSpikeSession(
        IEnumerable<INativeDeviceNotificationPrototype> prototypes,
        IDeviceInterfaceMetadataResolver metadataResolver,
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        int rawEventCapacity = 1024,
        int metadataCacheCapacity = 4096)
    {
        ArgumentNullException.ThrowIfNull(prototypes);
        ArgumentNullException.ThrowIfNull(metadataResolver);
        ArgumentNullException.ThrowIfNull(interfaceClasses);

        if (rawEventCapacity is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(rawEventCapacity),
                "Raw event capacity must be between 1 and 100,000.");
        }

        _prototypes = prototypes.ToArray();

        if (_prototypes.Length == 0)
        {
            throw new ArgumentException(
                "At least one prototype is required.",
                nameof(prototypes));
        }

        if (interfaceClasses.Count == 0)
        {
            throw new ArgumentException(
                "At least one interface class is required.",
                nameof(interfaceClasses));
        }

        _metadataResolver = metadataResolver;
        _interfaceClasses = interfaceClasses.ToArray();
        _cache = new DeviceInterfaceMetadataCache(
            metadataCacheCapacity);
        _rawEvents =
            Channel.CreateBounded<RawDeviceInterfaceNotification>(
                new BoundedChannelOptions(rawEventCapacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });
    }

    public int CachedInterfaceCount => _cache.Count;

    public long RejectedRawEventCount =>
        Interlocked.Read(ref _rejectedRawEvents);

    public async Task StartAsync(
        Func<DeviceNotificationObservation, ValueTask>
            observationHandler,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(observationHandler);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        _observationHandler = observationHandler;
        _runCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);
        _consumerTask = ConsumeAsync(
            _runCancellation.Token);
        var startedPrototypes =
            new List<INativeDeviceNotificationPrototype>(
                _prototypes.Length);

        try
        {
            foreach (INativeDeviceNotificationPrototype prototype in
                     _prototypes)
            {
                await prototype.StartAsync(
                        _interfaceClasses,
                        PublishRawEvent,
                        cancellationToken)
                    .ConfigureAwait(false);
                startedPrototypes.Add(prototype);
            }

            IReadOnlyList<PresentDeviceInterface> presentInterfaces =
                _metadataResolver.EnumeratePresent(
                    _interfaceClasses);

            foreach (PresentDeviceInterface present in
                     presentInterfaces)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _cache.Remember(
                    present.InterfacePath,
                    present.Metadata);
                await _rawEvents.Writer
                    .WriteAsync(
                        new RawDeviceInterfaceNotification(
                            DateTimeOffset.UtcNow,
                            "initial-enumeration",
                            DeviceNotificationChange.Present,
                            present.InterfaceClass.ClassGuid,
                            present.InterfacePath),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
            foreach (INativeDeviceNotificationPrototype prototype in
                     startedPrototypes.AsEnumerable().Reverse())
            {
                await prototype.StopAsync(
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }

            _runCancellation.Cancel();
            _rawEvents.Writer.TryComplete();

            if (_consumerTask is not null)
            {
                try
                {
                    await _consumerTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                    when (_runCancellation.IsCancellationRequested)
                {
                }
            }

            _runCancellation.Dispose();
            _runCancellation = null;
            _observationHandler = null;
            _cache.Clear();
            Interlocked.Exchange(ref _started, 0);
            throw;
        }
    }

    public async Task StopAsync(
        CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 0) == 0)
        {
            return;
        }

        Exception? firstFailure = null;

        foreach (INativeDeviceNotificationPrototype prototype in
                 _prototypes.Reverse())
        {
            try
            {
                await prototype.StopAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                firstFailure ??= exception;
            }
        }

        _rawEvents.Writer.TryComplete();
        Task? consumerTask = _consumerTask;

        if (consumerTask is not null)
        {
            try
            {
                await consumerTask
                    .WaitAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                firstFailure ??= exception;
            }
        }

        _runCancellation?.Cancel();
        _runCancellation?.Dispose();
        _runCancellation = null;
        _cache.Clear();
        _observationHandler = null;

        if (firstFailure is not null)
        {
            throw firstFailure;
        }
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
        finally
        {
            foreach (INativeDeviceNotificationPrototype prototype in
                     _prototypes)
            {
                await prototype.DisposeAsync()
                    .ConfigureAwait(false);
            }

            _cache.Clear();
        }
    }

    private void PublishRawEvent(
        RawDeviceInterfaceNotification notification)
    {
        if (!_rawEvents.Writer.TryWrite(notification))
        {
            Interlocked.Increment(ref _rejectedRawEvents);
        }
    }

    private async Task ConsumeAsync(
        CancellationToken cancellationToken)
    {
        await foreach (RawDeviceInterfaceNotification notification in
                       _rawEvents.Reader.ReadAllAsync(
                           cancellationToken)
                           .ConfigureAwait(false))
        {
            DeviceInterfaceMetadata? metadata;
            bool fromCache = false;
            string? errorCode = null;

            if (notification.Change ==
                    DeviceNotificationChange.Removal &&
                _cache.TryGet(
                    notification.InterfacePath,
                    out metadata))
            {
                fromCache = true;
            }
            else if (_metadataResolver.TryResolve(
                         notification.InterfacePath,
                         out metadata,
                         out errorCode) &&
                     metadata is not null)
            {
                _cache.Remember(
                    notification.InterfacePath,
                    metadata);
            }
            else if (_cache.TryGet(
                         notification.InterfacePath,
                         out metadata))
            {
                fromCache = true;
                errorCode = null;
            }

            DeviceInterfaceClassDefinition? interfaceClass =
                KnownDeviceInterfaceClasses.Find(
                    notification.InterfaceClassGuid);
            var observation =
                new DeviceNotificationObservation(
                    notification.TimestampUtc,
                    notification.Approach,
                    notification.Change,
                    interfaceClass?.Id ?? "unknown",
                    notification.InterfaceClassGuid,
                    notification.InterfacePath,
                    fromCache,
                    metadata,
                    errorCode);
            Func<DeviceNotificationObservation, ValueTask>? handler =
                _observationHandler;

            if (handler is not null)
            {
                await handler(observation).ConfigureAwait(false);
            }
        }
    }
}
