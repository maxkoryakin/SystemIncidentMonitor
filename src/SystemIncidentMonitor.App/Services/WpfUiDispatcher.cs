using System.Windows;
using System.Windows.Threading;

namespace SystemIncidentMonitor.App.Services;

public sealed class WpfUiDispatcher : IUiDispatcher
{
    private readonly Dispatcher? _dispatcher =
        System.Windows.Application.Current?.Dispatcher;

    public async ValueTask InvokeAsync(
        Action action,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();

        if (_dispatcher is null || _dispatcher.CheckAccess())
        {
            action();
            return;
        }

        await _dispatcher
            .InvokeAsync(
                action,
                DispatcherPriority.Background,
                cancellationToken)
            .Task
            .ConfigureAwait(false);
    }
}
