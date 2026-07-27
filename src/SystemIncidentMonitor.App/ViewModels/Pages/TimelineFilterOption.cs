using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SystemIncidentMonitor.App.ViewModels.Pages;

public sealed class TimelineFilterOption<TValue> :
    INotifyPropertyChanged
    where TValue : struct, Enum
{
    private bool _isSelected;

    public TimelineFilterOption(
        TValue value,
        string displayName,
        bool isSelected = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        Value = value;
        DisplayName = displayName;
        _isSelected = isSelected;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? SelectionChanged;

    public TValue Value { get; }

    public string DisplayName { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
