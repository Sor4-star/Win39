using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Win39.Core.Services.System;

namespace Win39.App.Controls;

public partial class LogConsoleControl : UserControl
{
    private const int MaxDisplayEntries = 400;
    private readonly ObservableCollection<LogEntry> _entries = [];
    private ILogService? _logService;

    public LogConsoleControl()
    {
        InitializeComponent();
        LogListBox.ItemsSource = _entries;
        Unloaded += OnUnloaded;
    }

    public void Attach(ILogService logService)
    {
        if (_logService is not null)
        {
            _logService.EntryAdded -= OnEntryAdded;
        }

        _logService = logService ?? throw new ArgumentNullException(nameof(logService));
        _entries.Clear();
        foreach (var entry in _logService.RecentEntries.TakeLast(MaxDisplayEntries))
        {
            _entries.Add(entry);
        }

        _logService.EntryAdded += OnEntryAdded;
        ScrollToBottom();
    }

    private void OnEntryAdded(LogEntry entry)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.InvokeAsync(() => AppendEntry(entry));
            return;
        }

        AppendEntry(entry);
    }

    private void AppendEntry(LogEntry entry)
    {
        _entries.Add(entry);
        while (_entries.Count > MaxDisplayEntries)
        {
            _entries.RemoveAt(0);
        }

        ScrollToBottom();
    }

    private void ScrollToBottom()
    {
        if (_entries.Count > 0)
        {
            LogListBox.ScrollIntoView(_entries[^1]);
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        _entries.Clear();
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (_entries.Count == 0)
        {
            return;
        }

        var sb = new StringBuilder();
        foreach (var entry in _entries)
        {
            sb.AppendLine($"[{entry.Timestamp:HH:mm:ss}] [{entry.Level}] [{entry.Source}] {entry.Message}");
        }

        try
        {
            Clipboard.SetText(sb.ToString());
        }
        catch
        {
            // Ignore clipboard contention errors.
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_logService is not null)
        {
            _logService.EntryAdded -= OnEntryAdded;
        }
    }
}
