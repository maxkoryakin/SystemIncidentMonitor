using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SystemIncidentMonitor.App.ViewModels;

public sealed class NavigationItemViewModel : INotifyPropertyChanged
{
    private bool _isSelected;

    public NavigationItemViewModel(
        string id,
        string title,
        string availabilityLabel,
        object? page)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(availabilityLabel);

        Id = id;
        Title = title;
        AvailabilityLabel = availabilityLabel;
        Page = page;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; }

    public string Title { get; }

    public string AvailabilityLabel { get; }

    public bool IsAvailable => Page is not null;

    public bool IsSelected
    {
        get => _isSelected;
        internal set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    internal object? Page { get; }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
