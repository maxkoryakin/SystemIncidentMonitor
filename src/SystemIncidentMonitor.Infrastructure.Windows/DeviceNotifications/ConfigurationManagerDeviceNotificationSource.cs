using System.Runtime.InteropServices;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class ConfigurationManagerDeviceNotificationSource :
    IDeviceInterfaceNotificationSource
{
    private const int MaximumInterfacePathCharacters = 4096;
    private readonly object _syncRoot = new();
    private readonly List<IntPtr> _registrations = [];
    private readonly NativeDeviceNotificationMethods
        .CmNotificationCallback _callback;
    private Action<RawDeviceInterfaceNotification>? _publish;
    private int _started;
    private bool _disposed;
    private long _rejectedCallbackCount;

    public ConfigurationManagerDeviceNotificationSource()
    {
        _callback = OnNotification;
    }

    public string Id => "configuration-manager";

    public int ActiveRegistrationCount
    {
        get
        {
            lock (_syncRoot)
            {
                return _registrations.Count;
            }
        }
    }

    public long RejectedCallbackCount =>
        Interlocked.Read(ref _rejectedCallbackCount);

    public Task StartAsync(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        Action<RawDeviceInterfaceNotification> publish,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(interfaceClasses);
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();

        if (interfaceClasses.Count == 0)
        {
            throw new ArgumentException(
                "At least one interface class is required.",
                nameof(interfaceClasses));
        }

        lock (_syncRoot)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_started == 1)
            {
                return Task.CompletedTask;
            }

            _started = 1;
            _publish = publish;
            var createdRegistrations = new List<IntPtr>(
                interfaceClasses.Count);

            try
            {
                foreach (DeviceInterfaceClassDefinition interfaceClass in
                         interfaceClasses)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IntPtr filter = CreateFilter(
                        interfaceClass.ClassGuid);

                    try
                    {
                        uint result = NativeDeviceNotificationMethods
                            .CmRegisterNotification(
                                filter,
                                IntPtr.Zero,
                                _callback,
                                out IntPtr registration);

                        if (result !=
                            NativeDeviceNotificationMethods.CrSuccess)
                        {
                            throw new InvalidOperationException(
                                $"CM_Register_Notification failed with CONFIGRET {result}.");
                        }

                        createdRegistrations.Add(registration);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(filter);
                    }
                }

                _registrations.AddRange(createdRegistrations);
                return Task.CompletedTask;
            }
            catch
            {
                ReleaseRegistrations(createdRegistrations);
                _publish = null;
                _started = 0;
                throw;
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_syncRoot)
        {
            if (_started == 0)
            {
                return Task.CompletedTask;
            }

            _started = 0;
            List<IntPtr> registrations = [.. _registrations];
            _registrations.Clear();

            try
            {
                ReleaseRegistrations(registrations);
            }
            finally
            {
                _publish = null;
            }

            return Task.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_syncRoot)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        using var timeout = new CancellationTokenSource(
            TimeSpan.FromSeconds(5));
        await StopAsync(timeout.Token).ConfigureAwait(false);
    }

    private uint OnNotification(
        IntPtr notification,
        IntPtr context,
        uint action,
        IntPtr eventData,
        uint eventDataSize)
    {
        _ = notification;
        _ = context;

#pragma warning disable CA1031 // Exceptions cannot cross a native callback boundary.
        try
        {
            if (eventData == IntPtr.Zero ||
                eventDataSize <=
                NativeDeviceNotificationMethods
                    .CmNotifyEventDataSymbolicLinkOffset)
            {
                return 0;
            }

            DeviceNotificationChange? change = action switch
            {
                0 => DeviceNotificationChange.Arrival,
                1 => DeviceNotificationChange.Removal,
                _ => null,
            };

            if (!change.HasValue)
            {
                return 0;
            }

            Guid classGuid = Marshal.PtrToStructure<Guid>(
                IntPtr.Add(
                    eventData,
                    NativeDeviceNotificationMethods
                        .CmNotifyEventDataClassGuidOffset));
            int maximumCharacters = checked(
                ((int)eventDataSize -
                 NativeDeviceNotificationMethods
                     .CmNotifyEventDataSymbolicLinkOffset) /
                sizeof(char));
            maximumCharacters = Math.Min(
                maximumCharacters,
                MaximumInterfacePathCharacters);
            string interfacePath =
                Marshal.PtrToStringUni(
                    IntPtr.Add(
                        eventData,
                        NativeDeviceNotificationMethods
                            .CmNotifyEventDataSymbolicLinkOffset),
                    maximumCharacters)?
                .TrimEnd('\0') ??
                string.Empty;

            if (interfacePath.Length > 0)
            {
                _publish?.Invoke(
                    new RawDeviceInterfaceNotification(
                        DateTimeOffset.UtcNow,
                        Id,
                        change.Value,
                        classGuid,
                        interfacePath));
            }
        }
        catch
        {
            Interlocked.Increment(
                ref _rejectedCallbackCount);
        }
#pragma warning restore CA1031

        return 0;
    }

    private static IntPtr CreateFilter(Guid classGuid)
    {
        IntPtr filter = Marshal.AllocHGlobal(
            NativeDeviceNotificationMethods
                .CmNotifyFilterSize);
        Marshal.Copy(
            new byte[
                NativeDeviceNotificationMethods
                    .CmNotifyFilterSize],
            startIndex: 0,
            filter,
            NativeDeviceNotificationMethods
                .CmNotifyFilterSize);
        Marshal.WriteInt32(
            filter,
            NativeDeviceNotificationMethods
                .CmNotifyFilterSize);
        Marshal.WriteInt32(
            filter,
            8,
            checked((int)NativeDeviceNotificationMethods
                .CmNotifyFilterTypeDeviceInterface));
        Marshal.StructureToPtr(
            classGuid,
            IntPtr.Add(
                filter,
                NativeDeviceNotificationMethods
                    .CmNotifyFilterClassGuidOffset),
            fDeleteOld: false);
        return filter;
    }

    private static void ReleaseRegistrations(
        IEnumerable<IntPtr> registrations)
    {
        uint firstFailure = NativeDeviceNotificationMethods.CrSuccess;

        foreach (IntPtr registration in registrations)
        {
            uint result = NativeDeviceNotificationMethods
                .CmUnregisterNotification(registration);

            if (firstFailure ==
                    NativeDeviceNotificationMethods.CrSuccess &&
                result != NativeDeviceNotificationMethods.CrSuccess)
            {
                firstFailure = result;
            }
        }

        if (firstFailure !=
            NativeDeviceNotificationMethods.CrSuccess)
        {
            throw new InvalidOperationException(
                $"CM_Unregister_Notification failed with CONFIGRET {firstFailure}.");
        }
    }
}
