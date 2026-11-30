using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Win39.App.ViewModels;

namespace Win39.App.Views.Pages;

public partial class PersonalizationPage : UserControl
{
    private bool _loadedOnce;
    private bool _isDraggingLayer;
    private Point _lastDragPoint;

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

    private void OnStudioPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not PersonalizationViewModel vm || vm.WallpaperStudio.SelectedLayer is null)
            return;

        if (sender is FrameworkElement fe)
        {
            _isDraggingLayer = true;
            _lastDragPoint = e.GetPosition(fe);
            fe.CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnStudioPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingLayer || DataContext is not PersonalizationViewModel vm)
            return;

        if (sender is FrameworkElement fe && fe.ActualWidth > 1 && fe.ActualHeight > 1)
        {
            var current = e.GetPosition(fe);
            double dx = (current.X - _lastDragPoint.X) / fe.ActualWidth;
            double dy = (current.Y - _lastDragPoint.Y) / fe.ActualHeight;
            _lastDragPoint = current;
            vm.WallpaperStudio.MoveSelectedLayerByDelta(dx, dy);
        }
    }

    private void OnStudioPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingLayer && sender is FrameworkElement fe)
        {
            _isDraggingLayer = false;
            fe.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void OnStudioPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DataContext is not PersonalizationViewModel vm || vm.WallpaperStudio.SelectedLayer is null)
            return;

        double delta = e.Delta > 0 ? 0.06 : -0.06;
        vm.WallpaperStudio.ScaleSelectedLayerByDelta(delta);
        e.Handled = true;
    }
}
