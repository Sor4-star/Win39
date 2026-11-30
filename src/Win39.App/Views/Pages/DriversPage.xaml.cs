using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class DriversPage : UserControl
{
    private bool _loadedOnce;

    public DriversPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_loadedOnce && DataContext is DriversViewModel vm)
        {
            _loadedOnce = true;
            _ = vm.ScanDevicesCommand.ExecuteAsync(null);
        }
    }
}
