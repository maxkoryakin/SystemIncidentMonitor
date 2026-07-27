using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SystemIncidentMonitor.Infrastructure.Windows.DeviceNotifications;

public sealed class WindowMessageDeviceNotificationPrototype :
    INativeDeviceNotificationPrototype
{
    private const int MaximumInterfacePathCharacters = 4096;
    private readonly object _syncRoot = new();
    private readonly NativeDeviceNotificationMethods
        .WindowProcedure _windowProcedure;
    private readonly List<IntPtr> _registrations = [];
    private Thread? _windowThread;
    private TaskCompletionSource<bool>? _startedSignal;
    private TaskCompletionSource<bool>? _stoppedSignal;
    private Action<RawDeviceInterfaceNotification>? _publish;
    private IReadOnlyList<DeviceInterfaceClassDefinition>?
        _interfaceClasses;
    private IntPtr _windowHandle;
    private int _started;
    private bool _disposed;
    private long _rejectedCallbackCount;

    public WindowMessageDeviceNotificationPrototype()
    {
        _windowProcedure = ProcessWindowMessage;
    }

    public string Id => "register-device-notification-window";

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

    public async Task StartAsync(
        IReadOnlyList<DeviceInterfaceClassDefinition> interfaceClasses,
        Action<RawDeviceInterfaceNotification> publish,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(interfaceClasses);
        ArgumentNullException.ThrowIfNull(publish);
        cancellationToken.ThrowIfCancellationRequested();

        if (interfaceClasses.Count == 0)
        {
            throw new ArgumentException(
                "At least one interface class is required.",
                nameof(interfaceClasses));
        }

        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        _publish = publish;
        _interfaceClasses = interfaceClasses.ToArray();
        _startedSignal = CreateSignal();
        _stoppedSignal = CreateSignal();
        _windowThread = new Thread(RunWindowThread)
        {
            IsBackground = true,
            Name = "SIM device-notification spike window",
        };
        _windowThread.Start();

        try
        {
            await _startedSignal.Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            await StopAfterFailedStartAsync().ConfigureAwait(false);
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

        TaskCompletionSource<bool>? stoppedSignal;
        IntPtr windowHandle;

        lock (_syncRoot)
        {
            stoppedSignal = _stoppedSignal;
            windowHandle = _windowHandle;
        }

        if (windowHandle != IntPtr.Zero)
        {
            _ = NativeDeviceNotificationMethods.PostMessage(
                windowHandle,
                NativeDeviceNotificationMethods.WmClose,
                IntPtr.Zero,
                IntPtr.Zero);
        }

        if (stoppedSignal is not null)
        {
            await stoppedSignal.Task
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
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
        await StopAsync(timeout.Token).ConfigureAwait(false);
    }

    private void RunWindowThread()
    {
        string className =
            $"SystemIncidentMonitor.DeviceSpike.{Guid.NewGuid():N}";
        IntPtr instance = NativeDeviceNotificationMethods
            .GetModuleHandle(moduleName: null);
        ushort classAtom = 0;

        try
        {
            var windowClass =
                new NativeDeviceNotificationMethods.WindowClass
                {
                    WindowProcedure = _windowProcedure,
                    Instance = instance,
                    ClassName = className,
                };
            classAtom = NativeDeviceNotificationMethods
                .RegisterClass(ref windowClass);

            if (classAtom == 0)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "RegisterClass failed.");
            }

            IntPtr window = NativeDeviceNotificationMethods
                .CreateWindowEx(
                    extendedStyle: 0,
                    className,
                    "System Incident Monitor device spike",
                    style: 0,
                    x: 0,
                    y: 0,
                    width: 0,
                    height: 0,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    instance,
                    IntPtr.Zero);

            if (window == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "CreateWindowEx failed.");
            }

            lock (_syncRoot)
            {
                _windowHandle = window;
            }

            RegisterInterfaceClasses(window);
            _startedSignal?.TrySetResult(true);

            while (true)
            {
                int result = NativeDeviceNotificationMethods
                    .GetMessage(
                        out NativeDeviceNotificationMethods
                            .NativeMessage message,
                        IntPtr.Zero,
                        messageFilterMinimum: 0,
                        messageFilterMaximum: 0);

                if (result == 0)
                {
                    break;
                }

                if (result < 0)
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "GetMessage failed.");
                }

                _ = NativeDeviceNotificationMethods
                    .TranslateMessage(ref message);
                _ = NativeDeviceNotificationMethods
                    .DispatchMessage(ref message);
            }
        }
        catch (Exception exception)
        {
            _startedSignal?.TrySetException(exception);
        }
        finally
        {
            int cleanupError = ReleaseRegistrations();
            IntPtr window;

            lock (_syncRoot)
            {
                window = _windowHandle;
                _windowHandle = IntPtr.Zero;
            }

            if (window != IntPtr.Zero)
            {
                if (!NativeDeviceNotificationMethods
                        .DestroyWindow(window) &&
                    cleanupError == 0)
                {
                    cleanupError =
                        Marshal.GetLastWin32Error();
                }
            }

            if (classAtom != 0)
            {
                if (!NativeDeviceNotificationMethods
                        .UnregisterClass(className, instance) &&
                    cleanupError == 0)
                {
                    cleanupError =
                        Marshal.GetLastWin32Error();
                }
            }

            _publish = null;
            _interfaceClasses = null;
            _windowThread = null;
            Interlocked.Exchange(ref _started, 0);

            if (cleanupError == 0)
            {
                _stoppedSignal?.TrySetResult(true);
            }
            else
            {
                _stoppedSignal?.TrySetException(
                    new Win32Exception(
                        cleanupError,
                        "Native window notification cleanup failed."));
            }
        }
    }

    private void RegisterInterfaceClasses(IntPtr window)
    {
        IReadOnlyList<DeviceInterfaceClassDefinition>
            interfaceClasses =
            _interfaceClasses ??
            throw new InvalidOperationException(
                "Interface classes were not initialized.");

        foreach (DeviceInterfaceClassDefinition interfaceClass in
                 interfaceClasses)
        {
            var filter =
                new NativeDeviceNotificationMethods
                    .DeviceBroadcastInterface
                {
                    Size = checked((uint)Marshal.SizeOf<
                        NativeDeviceNotificationMethods
                            .DeviceBroadcastInterface>()),
                    DeviceType =
                        NativeDeviceNotificationMethods
                            .DbtDeviceTypeDeviceInterface,
                    ClassGuid = interfaceClass.ClassGuid,
                };
            IntPtr filterPointer =
                Marshal.AllocHGlobal(checked((int)filter.Size));

            try
            {
                Marshal.StructureToPtr(
                    filter,
                    filterPointer,
                    fDeleteOld: false);
                IntPtr registration =
                    NativeDeviceNotificationMethods
                        .RegisterDeviceNotification(
                            window,
                            filterPointer,
                            NativeDeviceNotificationMethods
                                .DeviceNotifyWindowHandle);

                if (registration == IntPtr.Zero)
                {
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "RegisterDeviceNotification failed.");
                }

                lock (_syncRoot)
                {
                    _registrations.Add(registration);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(filterPointer);
            }
        }
    }

    private IntPtr ProcessWindowMessage(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam)
    {
        if (message == NativeDeviceNotificationMethods.WmClose)
        {
            _ = NativeDeviceNotificationMethods
                .DestroyWindow(window);
            return IntPtr.Zero;
        }

        if (message == NativeDeviceNotificationMethods.WmDestroy)
        {
            lock (_syncRoot)
            {
                _windowHandle = IntPtr.Zero;
            }

            NativeDeviceNotificationMethods.PostQuitMessage(
                exitCode: 0);
            return IntPtr.Zero;
        }

        if (message ==
            NativeDeviceNotificationMethods.WmDeviceChange)
        {
            PublishDeviceChange(wParam, lParam);
        }

        return NativeDeviceNotificationMethods.DefWindowProc(
            window,
            message,
            wParam,
            lParam);
    }

    private void PublishDeviceChange(
        IntPtr wParam,
        IntPtr lParam)
    {
#pragma warning disable CA1031 // Exceptions cannot cross a native window callback boundary.
        try
        {
            if (lParam == IntPtr.Zero)
            {
                return;
            }

            nuint eventCode =
                unchecked((nuint)wParam.ToInt64());
            DeviceNotificationChange? change = eventCode switch
            {
                NativeDeviceNotificationMethods.DbtDeviceArrival =>
                    DeviceNotificationChange.Arrival,
                NativeDeviceNotificationMethods
                        .DbtDeviceRemoveComplete =>
                    DeviceNotificationChange.Removal,
                _ => null,
            };

            if (!change.HasValue ||
                unchecked((uint)Marshal.ReadInt32(
                    lParam,
                    4)) !=
                NativeDeviceNotificationMethods
                    .DbtDeviceTypeDeviceInterface)
            {
                return;
            }

            uint structureSize =
                unchecked((uint)Marshal.ReadInt32(lParam));

            if (structureSize <= 28)
            {
                return;
            }

            Guid classGuid = Marshal.PtrToStructure<Guid>(
                IntPtr.Add(lParam, 12));
            int maximumCharacters = Math.Min(
                checked((int)((structureSize - 28) /
                              sizeof(char))),
                MaximumInterfacePathCharacters);
            string interfacePath =
                Marshal.PtrToStringUni(
                    IntPtr.Add(lParam, 28),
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
    }

    private int ReleaseRegistrations()
    {
        List<IntPtr> registrations;
        int firstError = 0;

        lock (_syncRoot)
        {
            registrations = [.. _registrations];
            _registrations.Clear();
        }

        foreach (IntPtr registration in registrations)
        {
            if (!NativeDeviceNotificationMethods
                    .UnregisterDeviceNotification(registration) &&
                firstError == 0)
            {
                firstError = Marshal.GetLastWin32Error();
            }
        }

        return firstError;
    }

    private async Task StopAfterFailedStartAsync()
    {
        TaskCompletionSource<bool>? stoppedSignal;
        TaskCompletionSource<bool>? startedSignal =
            _startedSignal;

        lock (_syncRoot)
        {
            stoppedSignal = _stoppedSignal;
        }

        if (stoppedSignal is not null)
        {
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(5));

            while (!stoppedSignal.Task.IsCompleted)
            {
                IntPtr window;

                lock (_syncRoot)
                {
                    window = _windowHandle;
                }

                if (window != IntPtr.Zero)
                {
                    _ = NativeDeviceNotificationMethods
                        .PostMessage(
                            window,
                            NativeDeviceNotificationMethods.WmClose,
                            IntPtr.Zero,
                            IntPtr.Zero);
                    break;
                }

                Task startupTask =
                    startedSignal?.Task ??
                    Task.CompletedTask;
                await Task.WhenAny(
                        startupTask,
                        Task.Delay(
                            TimeSpan.FromMilliseconds(25),
                            timeout.Token))
                    .ConfigureAwait(false);
            }

            await stoppedSignal.Task
                .WaitAsync(timeout.Token)
                .ConfigureAwait(false);
        }
    }

    private static TaskCompletionSource<bool> CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
