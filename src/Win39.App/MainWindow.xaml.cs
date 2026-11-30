using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Win39.App.ViewModels;
using Win39.App.Views.Dialogs;
using Win39.Core.Services.System;
using Wpf.Ui.Controls;

namespace Win39.App;

public partial class MainWindow : FluentWindow
{
    private readonly IServiceProvider _serviceProvider;
    private readonly MainViewModel _viewModel;

    public MainWindow(
        MainViewModel viewModel,
        ILogService logService,
        IServiceProvider serviceProvider)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _serviceProvider = serviceProvider;

        DataContext = _viewModel;
        LogConsole.Attach(logService);

        _viewModel.OpenWizardRequested += ShowPostInstallWizard;
        _viewModel.Dashboard.OpenWizardRequested += ShowPostInstallWizard;
        _viewModel.Dashboard.NavigateRequested += key => _viewModel.Navigate(key);
    }

    private void ShowPostInstallWizard()
    {
        var wizard = _serviceProvider.GetRequiredService<PostInstallWizardWindow>();
        wizard.Owner = this;
        wizard.ShowDialog();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Monitor.StopMonitoring();
        base.OnClosed(e);
    }
}
