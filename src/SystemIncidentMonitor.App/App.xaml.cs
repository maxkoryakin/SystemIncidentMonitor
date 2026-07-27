using System.ComponentModel;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.Logging;
using SystemIncidentMonitor.App.Views;

namespace SystemIncidentMonitor.App;

public partial class App : System.Windows.Application
{
    private static readonly TimeSpan HostShutdownTimeout = TimeSpan.FromSeconds(5);
    private static readonly Action<ILogger, Exception?> ShutdownRequested =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(1, nameof(ShutdownRequested)),
            "Application shutdown requested.");
    private static readonly Action<ILogger, string, Exception?>
        StartupFailed = LoggerMessage.Define<string>(
            LogLevel.Critical,
            new EventId(2, nameof(StartupFailed)),
            "Application startup failed with {ExceptionType}.");
    private static readonly Action<ILogger, string, Exception?>
        ShutdownFailed = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(3, nameof(ShutdownFailed)),
            "Application shutdown operation failed with {ExceptionType}.");

    private IHost? _host;
    private bool _shutdownInProgress;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            _host = AppHost.Build(e.Args);
            await _host.StartAsync().ConfigureAwait(true);

            MainWindow window = _host.Services.GetRequiredService<MainWindow>();
            MainWindow = window;
            window.Closing += OnMainWindowClosing;
            window.Show();
        }
        catch (Exception exception)
        {
            LogStartupFailure(exception);

            MessageBox.Show(
                "System Incident Monitor could not start. Review the internal log for details.",
                "Startup failure",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            await StopHostAsync().ConfigureAwait(true);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        _host = null;
        base.OnExit(e);
    }

    private async void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;

        if (_shutdownInProgress || sender is not MainWindow window)
        {
            return;
        }

        _shutdownInProgress = true;
        window.IsEnabled = false;

        ILogger<App>? logger = _host?.Services.GetService<ILogger<App>>();

        if (logger is not null)
        {
            ShutdownRequested(logger, null);
        }

        await StopHostAsync().ConfigureAwait(true);

        window.Closing -= OnMainWindowClosing;
        window.Close();
        Shutdown();
    }

    private async Task StopHostAsync()
    {
        IHost? host = _host;

        if (host is null)
        {
            return;
        }

        ILogger<App>? logger = host.Services.GetService<ILogger<App>>();

#pragma warning disable CA1031 // Shutdown must continue after component failures.
        try
        {
            using var stopTimeout = new CancellationTokenSource(HostShutdownTimeout);
            await host.StopAsync(stopTimeout.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Shutdown remains bounded. The process will continue disposing resources.
        }
        catch (Exception exception)
        {
            LogShutdownFailure(logger, exception);
        }
        finally
        {
            LocalFileLoggerProvider? fileLogger =
                host.Services.GetService<LocalFileLoggerProvider>();

            if (fileLogger is not null)
            {
                using var flushTimeout = new CancellationTokenSource(HostShutdownTimeout);

                try
                {
                    await fileLogger.FlushAsync(flushTimeout.Token).ConfigureAwait(true);
                }
                catch (OperationCanceledException)
                {
                    // A bounded shutdown takes priority over waiting indefinitely for log I/O.
                }
                catch (Exception exception)
                {
                    LogShutdownFailure(logger, exception);
                }
            }

            try
            {
                await DisposeHostAsync().ConfigureAwait(true);
            }
            catch (Exception exception)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Host disposal failed with {exception.GetType().Name}.");
            }
        }
#pragma warning restore CA1031
    }

    private async Task DisposeHostAsync()
    {
        IHost? host = Interlocked.Exchange(ref _host, null);

        if (host is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(true);
        }
        else
        {
            host?.Dispose();
        }
    }

    private void LogStartupFailure(Exception exception)
    {
        ILogger<App>? logger = _host?.Services.GetService<ILogger<App>>();

        if (logger is not null)
        {
            StartupFailed(logger, exception.GetType().Name, null);
        }
    }

    private static void LogShutdownFailure(
        ILogger<App>? logger,
        Exception exception)
    {
        if (logger is not null)
        {
            ShutdownFailed(logger, exception.GetType().Name, null);
        }
    }
}
