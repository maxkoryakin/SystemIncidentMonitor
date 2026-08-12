using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SystemIncidentMonitor.App.Hosting;
using SystemIncidentMonitor.App.ViewModels;
using SystemIncidentMonitor.App.Views;
using Xunit;

namespace SystemIncidentMonitor.App.Tests.Views;

[Collection("WPF layout")]
public sealed class TimelinePageLayoutTests
{
    [Fact]
    public void LiveTimelineGridRemainsVisibleAtMinimumWindowSize()
    {
        Exception? failure = null;
        using var completed = new ManualResetEventSlim();
        var thread = new Thread(
            () =>
            {
                try
                {
                    VerifyMinimumWindowLayout();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                finally
                {
                    completed.Set();
                }
            });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(
            completed.Wait(
                TimeSpan.FromSeconds(20),
                TestContext.Current.CancellationToken),
            "The WPF layout check did not finish within 20 seconds.");
        Assert.Null(failure);
    }

    private static void VerifyMinimumWindowLayout()
    {
        string testDirectory = Path.Combine(
            Path.GetTempPath(),
            "SystemIncidentMonitor.Tests",
            Guid.NewGuid().ToString("N"));
        var application = new SystemIncidentMonitor.App.App();
        application.InitializeComponent();
        IHost host = AppHost.Build(
            [],
            testDirectory,
            Path.Combine(testDirectory, "data", "events.db"),
            startInSessionOnlyMode: true,
            enableDeviceCollector: false,
            enableEventLogCollectors: false,
            enableProcessCollector: false);

        try
        {
            MainWindowViewModel viewModel =
                host.Services.GetRequiredService<MainWindowViewModel>();
            MainWindow window = host.Services.GetRequiredService<MainWindow>();
            NavigationItemViewModel timeline = Assert.Single(
                viewModel.NavigationItems,
                item => item.Id == "timeline");

            viewModel.NavigateCommand.Execute(timeline);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            window.UpdateLayout();

            DataGrid grid = Assert.IsType<DataGrid>(
                FindDescendant(
                    window,
                    element =>
                        AutomationProperties.GetAutomationId(element) ==
                        "LiveTimelineGrid"));

            Assert.True(
                grid.ActualHeight >= 60,
                $"The live timeline grid collapsed to {grid.ActualHeight:0.#} pixels.");

            window.Close();
        }
        finally
        {
            host.Dispose();
            application.Shutdown();

            try
            {
                Directory.Delete(testDirectory, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
    }

    private static DependencyObject? FindDescendant(
        DependencyObject parent,
        Func<DependencyObject, bool> predicate)
    {
        for (int index = 0;
             index < VisualTreeHelper.GetChildrenCount(parent);
             index++)
        {
            DependencyObject child =
                VisualTreeHelper.GetChild(parent, index);

            if (predicate(child))
            {
                return child;
            }

            DependencyObject? descendant =
                FindDescendant(child, predicate);

            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }
}

[CollectionDefinition("WPF layout", DisableParallelization = true)]
public sealed class WpfLayoutCollectionDefinition;
