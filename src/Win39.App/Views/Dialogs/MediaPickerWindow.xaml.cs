using System;
using System.Windows;
using Win39.Core.Services.System;
using Wpf.Ui.Controls;

namespace Win39.App.Views.Dialogs;

public partial class MediaPickerWindow : FluentWindow
{
    public MediaPickerWindow(AppPaths paths, ILogService log, string title, string initialPortal, string initialQuery)
    {
        InitializeComponent();
        Title = $"Win39 — {title}";
        PickerBrowser.Configure(paths, log, initialPortal, initialQuery);
        PickerBrowser.MediaCaptured += OnMediaCaptured;
        Closed += (_, _) => PickerBrowser.DisposeBrowser();
    }

    public string? CapturedFilePath { get; private set; }

    private void OnMediaCaptured(string path)
    {
        CapturedFilePath = path;
        DialogResult = true;
        Close();
    }

    public static string? PickOnline(AppPaths paths, ILogService log, string title, string initialPortal, string initialQuery = "hatsune miku")
    {
        var win = new MediaPickerWindow(paths, log, title, initialPortal, initialQuery)
        {
            Owner = Application.Current?.MainWindow
        };

        return win.ShowDialog() == true ? win.CapturedFilePath : null;
    }
}
