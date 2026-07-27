using System.Windows;
using SystemIncidentMonitor.App.ViewModels;

namespace SystemIncidentMonitor.App.Views;

public partial class MainWindow : Window
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
