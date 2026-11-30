using System;
using System.IO;
using System.Text.Json;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Settings;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppPaths _paths;
    private readonly ILogService _log;

    public SettingsService(AppPaths paths, ILogService log)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public AppSettings Load()
    {
        if (!File.Exists(_paths.SettingsFile))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(_paths.SettingsFile);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            if (settings is null)
            {
                _log.Warn(nameof(SettingsService), $"Settings file '{_paths.SettingsFile}' deserialized to null. Using defaults.");
                return new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(settings.SkinId))
            {
                settings.SkinId = "classic-miku";
            }

            if (string.IsNullOrWhiteSpace(settings.Language))
            {
                settings.Language = "pt-BR";
            }

            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Warn(nameof(SettingsService), $"Failed to load settings from '{_paths.SettingsFile}': {ex.Message}. Using defaults.");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var directory = Path.GetDirectoryName(_paths.SettingsFile);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(settings, SerializerOptions);
        var tempFile = _paths.SettingsFile + ".tmp";
        File.WriteAllText(tempFile, json);
        File.Move(tempFile, _paths.SettingsFile, overwrite: true);

        _log.Info(nameof(SettingsService), $"Saved settings (SkinId={settings.SkinId}, Language={settings.Language}).");
    }
}
