using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class AppStorePage : UserControl
{
    private bool _loadedOnce;

    public AppStorePage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_loadedOnce && DataContext is AppStoreViewModel vm)
        {
            _loadedOnce = true;
            _ = vm.InitializeCommand.ExecuteAsync(null);
        }
    }
}
