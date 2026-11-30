using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Tweaks;

public sealed class TweakBackupStore
{
    private const string LogSource = nameof(TweakBackupStore);
    private const string BackupFileName = "tweaks-backup.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly Lock _syncRoot = new();
    private readonly AppPaths _paths;
    private readonly ILogService _log;
    private readonly string _backupFilePath;
    private readonly Dictionary<string, TweakBaselineEntry> _entries;

    public TweakBackupStore(AppPaths paths, ILogService log)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _backupFilePath = Path.Combine(_paths.ProtectedBackupsDirectory, BackupFileName);
        _entries = LoadFromDisk();
    }

    public AppPaths Paths => _paths;

    public void RecordBaselineIfMissing(string key, TweakBaselineEntry entry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(entry);

        lock (_syncRoot)
        {
            if (_entries.ContainsKey(key))
            {
                return;
            }

            _entries[key] = entry;
            SaveToDiskLocked();
        }
    }

    public TweakBaselineEntry? GetBaseline(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        lock (_syncRoot)
        {
            return _entries.TryGetValue(key, out var entry) ? entry : null;
        }
    }

    public IReadOnlyDictionary<string, TweakBaselineEntry> GetAll()
    {
        lock (_syncRoot)
        {
            return new Dictionary<string, TweakBaselineEntry>(_entries, StringComparer.OrdinalIgnoreCase);
        }
    }

    public void RemoveBaseline(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        lock (_syncRoot)
        {
            if (_entries.Remove(key))
            {
                SaveToDiskLocked();
            }
        }
    }

    private Dictionary<string, TweakBaselineEntry> LoadFromDisk()
    {
        var result = new Dictionary<string, TweakBaselineEntry>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_backupFilePath))
        {
            return result;
        }

        try
        {
            var json = File.ReadAllText(_backupFilePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, TweakBaselineEntry>>(json, JsonOptions);
            if (loaded is not null)
            {
                foreach (var (k, v) in loaded)
                {
                    if (!string.IsNullOrWhiteSpace(k) && v is not null)
                    {
                        result[k] = v;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.Warn(LogSource, $"Failed to load tweaks backup from '{_backupFilePath}': {ex.Message}");
        }

        return result;
    }

    private void SaveToDiskLocked()
    {
        try
        {
            var directory = _paths.ProtectedBackupsDirectory;
            Directory.CreateDirectory(directory);
            ProtectedStorageAcl.ApplyAdminOnlyDirectoryAclIfElevated(directory, _paths.IsPortable, _log, LogSource);

            var tempPath = Path.Combine(directory, $"{BackupFileName}.{Guid.NewGuid():N}.tmp");
            var json = JsonSerializer.Serialize(_entries, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _backupFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, $"Failed to persist tweaks backup to '{_backupFilePath}'.", ex);
            throw;
        }
    }
}
