using System.Windows;
using Win39.App.ViewModels;

namespace Win39.App.Views.Dialogs;

public partial class PostInstallWizardWindow : Window
{
    public PostInstallWizardWindow(PostInstallWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
