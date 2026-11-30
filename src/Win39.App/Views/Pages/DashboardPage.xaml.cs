using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class DashboardPage : UserControl
{
    private bool _loadedOnce;

    public DashboardPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_loadedOnce && DataContext is DashboardViewModel vm)
        {
            _loadedOnce = true;
            _ = vm.RefreshCommand.ExecuteAsync(null);
        }
    }
}
