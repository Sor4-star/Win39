using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class MonitorPage : UserControl
{
    public MonitorPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MonitorViewModel vm)
        {
            vm.StartMonitoring();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MonitorViewModel vm)
        {
            vm.StopMonitoring();
        }
    }
}
