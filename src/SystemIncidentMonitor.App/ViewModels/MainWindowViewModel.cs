using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.ViewModels.Pages;

namespace SystemIncidentMonitor.App.ViewModels;

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private NavigationItemViewModel _selectedNavigationItem;
    private object _currentPage;

    public MainWindowViewModel(
        DashboardPageViewModel dashboardPage,
        TimelinePageViewModel timelinePage,
        ConfigurationPageViewModel configurationPage,
        DocumentationPageViewModel documentationPage,
        ApplicationFeatureState featureState)
    {
        ApplicationName = "System Incident Monitor";
        Version = typeof(MainWindowViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion ?? "development";
        MonitoringStatus = featureState.MonitoringStatus;
        HostDescription = featureState.HostDescription;
        FooterDescription = featureState.FooterDescription;
        PrivacyDescription =
            "Offline by design. No telemetry, input capture, or automatic export.";
        NavigationItems =
        [
            new(
                "dashboard",
                "Dashboard",
                "Available",
                dashboardPage),
            new(
                "timeline",
                "Live timeline",
                "Available",
                timelinePage),
            new(
                "incidents",
                "Incidents",
                "Later",
                page: null),
            new(
                "configuration",
                "Configuration",
                "Available",
                configurationPage),
            new(
                "documentation",
                "How it works",
                "Available",
                documentationPage),
        ];

        _selectedNavigationItem = NavigationItems[0];
        _selectedNavigationItem.IsSelected = true;
        _currentPage = dashboardPage;
        NavigateCommand = new DelegateCommand(
            Navigate,
            parameter =>
                parameter is NavigationItemViewModel { IsAvailable: true });
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string ApplicationName { get; }

    public string Version { get; }

    public string MonitoringStatus { get; }

    public string HostDescription { get; }

    public string FooterDescription { get; }

    public string PrivacyDescription { get; }

    public IReadOnlyList<NavigationItemViewModel> NavigationItems { get; }

    public ICommand NavigateCommand { get; }

    public NavigationItemViewModel SelectedNavigationItem
    {
        get => _selectedNavigationItem;
        private set
        {
            if (ReferenceEquals(_selectedNavigationItem, value))
            {
                return;
            }

            _selectedNavigationItem.IsSelected = false;
            _selectedNavigationItem = value;
            _selectedNavigationItem.IsSelected = true;
            OnPropertyChanged();
        }
    }

    public object CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (ReferenceEquals(_currentPage, value))
            {
                return;
            }

            _currentPage = value;
            OnPropertyChanged();
        }
    }

    private void Navigate(object? parameter)
    {
        if (parameter is not NavigationItemViewModel
            {
                IsAvailable: true,
                Page: { } page,
            } navigationItem)
        {
            return;
        }

        SelectedNavigationItem = navigationItem;
        CurrentPage = page;
    }

    private void OnPropertyChanged(
        [CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
