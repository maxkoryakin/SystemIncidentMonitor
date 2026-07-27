using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using SystemIncidentMonitor.Core.Contracts;
using SystemIncidentMonitor.Core.Models;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class DeviceNotificationCollector :
    IEventCollector
{
    private const string MetadataAvailable = "available";
    private const string MetadataCached = "cached";
    private const string MetadataUnavailable = "unavailable";
    private readonly object _lifecycleSync = new();
    private readonly DeviceNotificationCollectorOptions _options;
    private readonly IDeviceInterfaceNotificationSource _notificationSource;
    private readonly IDeviceInterfaceMetadataResolver _metadataResolver;
    private readonly IDiagnosticEventNormalizer _normalizer;
    private readonly DeviceInterfaceMetadataCache _metadataCache;
    private CancellationTokenSource? _runCancellation;
    private int _started;
    private bool _disposed;
    private long _rejectedNotificationCount;
    private long _pendingRejectedNotificationCount;
    private long _observedSourceRejectionCount;

    public DeviceNotificationCollector(
        DeviceNotificationCollectorOptions options,
        IDeviceInterfaceNotificationSource notificationSource,
        IDeviceInterfaceMetadataResolver metadataResolver,
        IDiagnosticEventNormalizer normalizer)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(notificationSource);
        ArgumentNullException.ThrowIfNull(metadataResolver);
        ArgumentNullException.ThrowIfNull(normalizer);

        _options = options;
        _notificationSource = notificationSource;
        _metadataResolver = metadataResolver;
        _normalizer = normalizer;
        _metadataCache = new DeviceInterfaceMetadataCache(
            options.MetadataCacheCapacity);
    }

    public string Id => "windows-device-notifications";

    public string DisplayName => "Windows device notifications";

    public bool RequiresAdministrator => false;

    public CollectorStatus Status { get; private set; } =
        CollectorStatus.Stopped;

    public long RejectedNotificationCount =>
        Interlocked.Read(ref _rejectedNotificationCount);

    public int CachedInterfaceCount => _metadataCache.Count;

    public async Task StartAsync(
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        if (Interlocked.CompareExchange(ref _started, 1, 0) != 0)
        {
            throw new InvalidOperationException(
                "The device notification collector is already running.");
        }

        var rawEvents =
            Channel.CreateBounded<RawDeviceInterfaceNotification>(
                new BoundedChannelOptions(_options.RawEventCapacity)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false,
                });
        using var linkedCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken);

        lock (_lifecycleSync)
        {
            _runCancellation = linkedCancellation;
        }

        Status = CollectorStatus.Starting;

        try
        {
            await _notificationSource
                .StartAsync(
                    _options.InterfaceClasses,
                    notification =>
                        PublishRawNotification(
                            rawEvents.Writer,
                            notification),
                    cancellationToken)
                .ConfigureAwait(false);

            Status = CollectorStatus.Running;
            PopulatePresentMetadataCache();

            await ConsumeNotificationsAsync(
                    rawEvents.Reader,
                    writer,
                    linkedCancellation.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await StopNotificationSourceAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                rawEvents.Writer.TryComplete();
                _metadataCache.Clear();
                Status = CollectorStatus.Stopped;

                lock (_lifecycleSync)
                {
                    if (ReferenceEquals(
                            _runCancellation,
                            linkedCancellation))
                    {
                        _runCancellation = null;
                    }
                }

                Interlocked.Exchange(ref _started, 0);
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CancellationTokenSource? runCancellation;

        lock (_lifecycleSync)
        {
            runCancellation = _runCancellation;
        }

        runCancellation?.Cancel();
        await _notificationSource
            .StopAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        using var timeout = new CancellationTokenSource(
            _options.StopTimeout);

        try
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await _notificationSource
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                _metadataCache.Clear();
                Status = CollectorStatus.Stopped;
            }
        }
    }

    private void PublishRawNotification(
        ChannelWriter<RawDeviceInterfaceNotification> writer,
        RawDeviceInterfaceNotification notification)
    {
        if (writer.TryWrite(notification))
        {
            return;
        }

        Interlocked.Increment(ref _rejectedNotificationCount);
        Interlocked.Increment(
            ref _pendingRejectedNotificationCount);
    }

    private void PopulatePresentMetadataCache()
    {
#pragma warning disable CA1031 // Metadata failure must not stop base notifications.
        try
        {
            foreach (PresentDeviceInterface present in
                     _metadataResolver.EnumeratePresent(
                         _options.InterfaceClasses))
            {
                _metadataCache.Remember(
                    present.InterfacePath,
                    present.Metadata);
            }
        }
        catch
        {
            Status = CollectorStatus.Degraded;
        }
#pragma warning restore CA1031
    }

    private async Task ConsumeNotificationsAsync(
        ChannelReader<RawDeviceInterfaceNotification> reader,
        ChannelWriter<DiagnosticEvent> writer,
        CancellationToken cancellationToken)
    {
        await foreach (RawDeviceInterfaceNotification notification in
                       reader.ReadAllAsync(cancellationToken)
                           .ConfigureAwait(false))
        {
            await PublishLossWarningIfNeededAsync(
                    writer,
                    notification.TimestampUtc,
                    cancellationToken)
                .ConfigureAwait(false);

            DiagnosticEvent diagnosticEvent =
                CreateDeviceEvent(notification);
            await writer
                .WriteAsync(diagnosticEvent, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task PublishLossWarningIfNeededAsync(
        ChannelWriter<DiagnosticEvent> writer,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken)
    {
        long rejected =
            Interlocked.Exchange(
                ref _pendingRejectedNotificationCount,
                0);
        long sourceRejected =
            _notificationSource.RejectedCallbackCount;
        long sourceDelta = Math.Max(
            0,
            sourceRejected -
            Interlocked.Exchange(
                ref _observedSourceRejectionCount,
                sourceRejected));
        long totalRejected = checked(rejected + sourceDelta);

        if (totalRejected == 0)
        {
            return;
        }

        using JsonDocument payload = JsonDocument.Parse(
            $$"""
            {
              "rejectedNotificationCount": {{totalRejected}},
              "collectorQueueRejectedCount": {{rejected}},
              "nativeCallbackRejectedCount": {{sourceDelta}}
            }
            """);
        DiagnosticEvent warning = _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = timestampUtc,
                CollectorId = Id,
                Category = EventCategory.CollectorHealth,
                Severity = DiagnosticSeverity.Warning,
                EventType = "device-notification-loss",
                Source = DisplayName,
                Summary =
                    $"{totalRejected.ToString(CultureInfo.InvariantCulture)} device notification(s) could not be queued.",
                DetailedDescription =
                    "The native callback remained non-blocking, but the bounded collector buffer was full or a callback payload could not be copied. Review the surrounding timeline with this gap in mind.",
                CorrelationProperties =
                    new Dictionary<string, string>
                    {
                        ["collector.id"] = Id,
                    },
                RawPayload = payload.RootElement.Clone(),
            });
        await writer
            .WriteAsync(warning, cancellationToken)
            .ConfigureAwait(false);
    }

    private DiagnosticEvent CreateDeviceEvent(
        RawDeviceInterfaceNotification notification)
    {
        DeviceInterfaceClassDefinition? interfaceClass =
            _options.InterfaceClasses.FirstOrDefault(
                definition =>
                    definition.ClassGuid ==
                    notification.InterfaceClassGuid);
        bool metadataFromCache = false;
        string? metadataErrorCode = null;
        DeviceInterfaceMetadata? metadata = null;

        if (notification.Change == DeviceNotificationChange.Removal &&
            _metadataCache.TryGet(
                notification.InterfacePath,
                out DeviceInterfaceMetadata? cachedMetadata))
        {
            metadata = cachedMetadata;
            metadataFromCache = true;
        }
        else
        {
#pragma warning disable CA1031 // Metadata failure must not suppress the base event.
            try
            {
                if (_metadataResolver.TryResolve(
                        notification.InterfacePath,
                        out DeviceInterfaceMetadata? resolvedMetadata,
                        out metadataErrorCode))
                {
                    metadata = resolvedMetadata;

                    if (metadata is not null)
                    {
                        _metadataCache.Remember(
                            notification.InterfacePath,
                            metadata);
                    }
                }
            }
            catch
            {
                metadataErrorCode = "metadata-resolution-failed";
                Status = CollectorStatus.Degraded;
            }
#pragma warning restore CA1031
        }

        string metadataStatus = metadataFromCache
            ? MetadataCached
            : metadata is null
                ? MetadataUnavailable
                : MetadataAvailable;
        string changeName =
            notification.Change == DeviceNotificationChange.Removal
                ? "removed"
                : "arrived";
        string displayName = Limit(
                metadata?.FriendlyName ??
                interfaceClass?.DisplayName ??
                "Device interface",
                900) ??
            "Device interface";
        var correlationProperties =
            CreateCorrelationProperties(
                notification,
                interfaceClass,
                metadata);
        JsonElement rawPayload = CreateRawPayload(
            notification,
            interfaceClass,
            metadata,
            metadataStatus,
            metadataErrorCode);

        return _normalizer.Normalize(
            new DiagnosticEventDraft
            {
                TimestampUtc = notification.TimestampUtc,
                CollectorId = Id,
                Category = EventCategory.Device,
                Severity = notification.Change ==
                           DeviceNotificationChange.Removal
                    ? DiagnosticSeverity.Notice
                    : DiagnosticSeverity.Information,
                EventType = notification.Change ==
                            DeviceNotificationChange.Removal
                    ? "device-removal"
                    : "device-arrival",
                Source = "Windows Plug and Play",
                Summary = $"{displayName} {changeName}.",
                DetailedDescription =
                    metadata is null
                        ? "Windows reported the device-interface change in real time, but descriptive metadata was unavailable. The base notification is preserved."
                        : metadataFromCache
                            ? "Windows reported the device-interface removal in real time. Identity was restored from the bounded cache populated while the device was present."
                            : "Windows reported the device-interface arrival in real time and SetupAPI supplied the available descriptive metadata.",
                DeviceInstanceId = metadata?.DeviceInstanceId,
                CorrelationProperties = correlationProperties,
                RawPayload = rawPayload,
            });
    }

    private static Dictionary<string, string>
        CreateCorrelationProperties(
            RawDeviceInterfaceNotification notification,
            DeviceInterfaceClassDefinition? interfaceClass,
            DeviceInterfaceMetadata? metadata)
    {
        var properties = new Dictionary<string, string>(
            StringComparer.Ordinal)
        {
            ["device.change"] =
                notification.Change == DeviceNotificationChange.Removal
                    ? "removal"
                    : "arrival",
            ["device.interface.class"] =
                interfaceClass?.Id ??
                notification.InterfaceClassGuid.ToString("D"),
            ["device.interface.path-hash"] =
                HashInterfacePath(notification.InterfacePath),
        };

        AddIfAvailable(
            properties,
            "device.instance",
            metadata?.DeviceInstanceId);
        AddIfAvailable(
            properties,
            "device.parent",
            metadata?.ParentDeviceInstanceId);
        AddIfAvailable(
            properties,
            "device.vid",
            metadata?.VendorId);
        AddIfAvailable(
            properties,
            "device.pid",
            metadata?.ProductId);
        return properties;
    }

    private static JsonElement CreateRawPayload(
        RawDeviceInterfaceNotification notification,
        DeviceInterfaceClassDefinition? interfaceClass,
        DeviceInterfaceMetadata? metadata,
        string metadataStatus,
        string? metadataErrorCode)
    {
        var payload = new Dictionary<string, object?>(
            StringComparer.Ordinal)
        {
            ["change"] =
                notification.Change == DeviceNotificationChange.Removal
                    ? "removal"
                    : "arrival",
            ["interfaceClassId"] = interfaceClass?.Id,
            ["interfaceClassGuid"] =
                notification.InterfaceClassGuid.ToString("D"),
            ["interfacePath"] = notification.InterfacePath,
            ["metadataStatus"] = metadataStatus,
            ["metadataErrorCode"] = Limit(metadataErrorCode, 128),
            ["friendlyName"] = metadata?.FriendlyName,
            ["manufacturer"] = metadata?.Manufacturer,
            ["deviceClass"] = metadata?.DeviceClass,
            ["deviceInstanceId"] = metadata?.DeviceInstanceId,
            ["parentDeviceInstanceId"] =
                metadata?.ParentDeviceInstanceId,
            ["vendorId"] = metadata?.VendorId,
            ["productId"] = metadata?.ProductId,
            ["serialNumber"] = metadata?.SerialNumber,
        };

        return JsonSerializer.SerializeToElement(payload);
    }

    private static void AddIfAvailable(
        Dictionary<string, string> properties,
        string key,
        string? value)
    {
        string? limited = Limit(value, 1_024);

        if (limited is not null)
        {
            properties[key] = limited;
        }
    }

    private static string HashInterfacePath(string interfacePath)
    {
        byte[] hash = SHA256.HashData(
            Encoding.UTF8.GetBytes(interfacePath));
        return Convert.ToHexStringLower(hash);
    }

    private static string? Limit(
        string? value,
        int maximumLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string normalized = value.Trim();
        return normalized.Length <= maximumLength
            ? normalized
            : normalized[..maximumLength];
    }

    private async Task StopNotificationSourceAsync()
    {
        using var timeout = new CancellationTokenSource(
            _options.StopTimeout);
        await _notificationSource
            .StopAsync(timeout.Token)
            .ConfigureAwait(false);
    }
}
