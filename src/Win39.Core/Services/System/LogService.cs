using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Win39.Core.Services.System;

public sealed record LogEntry(DateTime Timestamp, string Level, string Source, string Message);

public interface ILogService
{
    event Action<LogEntry>? EntryAdded;

    IReadOnlyList<LogEntry> RecentEntries { get; }

    void Info(string source, string message);

    void Warn(string source, string message);

    void Error(string source, string message, Exception? ex = null);
}

public sealed class LogService : ILogService
{
    private readonly Lock _syncRoot = new();
    private readonly List<LogEntry> _entries = [];
    private readonly AppPaths? _appPaths;
    private readonly int _maxRecentEntries;

    public LogService(AppPaths? appPaths = null, int maxRecentEntries = 500)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRecentEntries);
        _appPaths = appPaths;
        _maxRecentEntries = maxRecentEntries;
    }

    public event Action<LogEntry>? EntryAdded;

    public IReadOnlyList<LogEntry> RecentEntries
    {
        get
        {
            lock (_syncRoot)
            {
                return _entries.ToArray();
            }
        }
    }

    public void Info(string source, string message) => Write("INFO", source, message);

    public void Warn(string source, string message) => Write("WARN", source, message);

    public void Error(string source, string message, Exception? ex = null)
    {
        var fullMessage = ex is null
            ? message
            : $"{message} ({ex.GetType().Name}: {ex.Message})";
        Write("ERROR", source, fullMessage);
    }

    private void Write(string level, string source, string message)
    {
        var entry = new LogEntry(
            DateTime.UtcNow,
            level,
            string.IsNullOrWhiteSpace(source) ? "Win39" : source,
            message ?? string.Empty);

        lock (_syncRoot)
        {
            _entries.Add(entry);
            if (_entries.Count > _maxRecentEntries)
            {
                _entries.RemoveAt(0);
            }

            TryAppendToLogFile(entry);
        }

        EntryAdded?.Invoke(entry);
    }

    private void TryAppendToLogFile(LogEntry entry)
    {
        if (_appPaths is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_appPaths.LogsDirectory);
            var logFile = Path.Combine(_appPaths.LogsDirectory, $"win39-{entry.Timestamp:yyyy-MM-dd}.log");
            var line = $"[{entry.Timestamp:O}] [{entry.Level}] [{entry.Source}] {entry.Message}{Environment.NewLine}";
            File.AppendAllText(logFile, line);
        }
        catch
        {
            // Logging must never crash callers if the disk is unavailable or read-only.
        }
    }
}
