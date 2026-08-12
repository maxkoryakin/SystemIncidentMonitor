using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using SystemIncidentMonitor.Application.Contracts;
using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class ConfigurationPageViewModel :
    INotifyPropertyChanged
{
    private readonly IWatchedProcessRegistry _registry;
    private string _newExecutableName = string.Empty;
    private string _statusMessage =
        "Add an executable name to begin watching it.";

    public ConfigurationPageViewModel(
        IWatchedProcessRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        WatchedProcesses = [];
        AddProcessCommand = new DelegateCommand(_ => AddProcess());
        RemoveProcessCommand = new DelegateCommand(RemoveProcess);
        RefreshFromRegistry();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<string> WatchedProcesses { get; }

    public ICommand AddProcessCommand { get; }

    public ICommand RemoveProcessCommand { get; }

    public string NewExecutableName
    {
        get => _newExecutableName;
        set
        {
            if (string.Equals(
                    _newExecutableName,
                    value,
                    StringComparison.Ordinal))
            {
                return;
            }

            _newExecutableName = value;
            OnPropertyChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (string.Equals(
                    _statusMessage,
                    value,
                    StringComparison.Ordinal))
            {
                return;
            }

            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    private void AddProcess()
    {
        if (!_registry.TryAdd(
                NewExecutableName,
                out string? normalized,
                out string? validationError))
        {
            StatusMessage = validationError ??
                "The executable could not be added.";
            return;
        }

        NewExecutableName = string.Empty;
        RefreshFromRegistry();
        StatusMessage =
            $"Watching {normalized}. Start or close it and check the Live timeline.";
    }

    private void RemoveProcess(object? parameter)
    {
        if (parameter is not string executableName ||
            !_registry.Remove(executableName))
        {
            StatusMessage =
                "The selected executable was not in the watched list.";
            return;
        }

        RefreshFromRegistry();
        StatusMessage =
            $"Stopped watching {executableName}.";
    }

    private void RefreshFromRegistry()
    {
        WatchedProcessSnapshot snapshot = _registry.GetSnapshot();
        WatchedProcesses.Clear();

        foreach (string executableName in snapshot.ExecutableNames)
        {
            WatchedProcesses.Add(executableName);
        }

        OnPropertyChanged(nameof(WatchedProcesses));
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
