using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class TweaksPage : UserControl
{
    private bool _loadedOnce;

    public TweaksPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_loadedOnce && DataContext is TweaksViewModel vm)
        {
            _loadedOnce = true;
            _ = vm.DetectStatesCommand.ExecuteAsync(null);
        }
    }
}
