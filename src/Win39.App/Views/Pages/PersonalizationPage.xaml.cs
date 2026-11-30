using System.Windows;
using System.Windows.Controls;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class PersonalizationPage : UserControl
{
    private bool _loadedOnce;

    public PersonalizationPage()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_loadedOnce && DataContext is PersonalizationViewModel vm)
        {
            _loadedOnce = true;
            MediaBrowserControl.Configure(vm.MediaAndWindow.Paths, vm.MediaAndWindow.Log, "tenor", "hatsune miku");
            MediaBrowserControl.MediaCaptured += path => vm.MediaAndWindow.OnMediaCaptured(path);
            _ = vm.RefreshCommand.ExecuteAsync(null);
        }
    }
}
