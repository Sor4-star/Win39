using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Win39.Core.Models;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Personalization;

public sealed record CursorTarget(string RegistryValueName, string NamePt, string NameEn);
public sealed record SoundEventTarget(string EventKey, string NamePt, string NameEn);

public sealed class CursorAndSoundService
{
    public const string CursorsSubKey = @"Control Panel\Cursors";
    public const string SoundsSubKeyPrefix = @"AppEvents\Schemes\Apps\.Default\";
    private const uint SpiSetCursors = 0x0057;
    private const uint SpifSendChange = 0x02;

    private static readonly CursorTarget[] CursorTargets =
    [
        new("Arrow", "Ponteiro Normal", "Normal Select"),
        new("Hand", "Seleção de Link", "Link Select"),
        new("AppStarting", "Trabalhando em Segundo Plano", "Working in Background"),
        new("Wait", "Ocupado", "Busy"),
        new("IBeam", "Seleção de Texto", "Text Select"),
        new("Crosshair", "Seleção de Precisão", "Precision Select")
    ];

    private static readonly SoundEventTarget[] SoundTargets =
    [
        new("Notification.Default", "Notificação do Windows", "Windows Notification"),
        new("DeviceConnect", "Conexão de Dispositivo (USB)", "Device Connect (USB)"),
        new("DeviceDisconnect", "Desconexão de Dispositivo (USB)", "Device Disconnect (USB)"),
        new("SystemHand", "Erro Crítico", "Critical Stop"),
        new("SystemExclamation", "Aviso / Exclamação", "Exclamation"),
        new("SystemAsterisk", "Informação / Asterisco", "Asterisk")
    ];

    private readonly AppPaths _paths;
    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly ILogService _log;

    public CursorAndSoundService(
        AppPaths paths,
        IRegistryAccessor registry,
        TweakBackupStore backupStore,
        ILogService log)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public string CursorsDirectory => Path.Combine(_paths.DataRoot, "cursors");
    public string SoundsDirectory => Path.Combine(_paths.DataRoot, "sounds");

    public IReadOnlyList<CursorTarget> GetCursorTargets() => CursorTargets;
    public IReadOnlyList<SoundEventTarget> GetSoundTargets() => SoundTargets;

    // === CURSORS ===

    public string GetCurrentCursorPath(string registryValueName)
    {
        var snap = _registry.ReadValue("HKCU", CursorsSubKey, registryValueName);
        return snap.Exists && snap.Value is string s ? s : string.Empty;
    }

    public string ApplyCursor(string registryValueName, string sourceCurOrAniPath)
    {
        if (!File.Exists(sourceCurOrAniPath))
        {
            throw new FileNotFoundException("Cursor file not found.", sourceCurOrAniPath);
        }

        Directory.CreateDirectory(CursorsDirectory);
        var ext = Path.GetExtension(sourceCurOrAniPath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".cur";

        var storedPath = Path.Combine(CursorsDirectory, $"{registryValueName}{ext.ToLowerInvariant()}");
        if (!string.Equals(Path.GetFullPath(sourceCurOrAniPath), Path.GetFullPath(storedPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceCurOrAniPath, storedPath, overwrite: true);
        }

        RecordBaseline($"cursor:{registryValueName}", "HKCU", CursorsSubKey, registryValueName);
        _registry.WriteValue("HKCU", CursorsSubKey, registryValueName, storedPath, "ExpandString");
        RefreshSystemCursors();

        _log.Info(nameof(CursorAndSoundService), $"Applied cursor '{registryValueName}' = '{storedPath}'.");
        return storedPath;
    }

    public void RestoreCursor(string registryValueName)
    {
        var baseline = _backupStore.GetBaseline($"cursor:{registryValueName}");
        if (baseline is not null && baseline.ExistedBefore && baseline.OriginalValueJson is not null)
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson) ?? string.Empty;
            _registry.WriteValue("HKCU", CursorsSubKey, registryValueName, original, "ExpandString");
        }
        else
        {
            _registry.WriteValue("HKCU", CursorsSubKey, registryValueName, string.Empty, "ExpandString");
        }

        RefreshSystemCursors();
        _log.Info(nameof(CursorAndSoundService), $"Restored default cursor for '{registryValueName}'.");
    }

    public void RestoreAllCursors()
    {
        foreach (var target in CursorTargets)
        {
            RestoreCursor(target.RegistryValueName);
        }
    }

    // === SYSTEM SOUNDS ===

    public string GetCurrentSoundPath(string eventKey)
    {
        var subKey = $"{SoundsSubKeyPrefix}{eventKey}\\.Current";
        var snap = _registry.ReadValue("HKCU", subKey, "");
        return snap.Exists && snap.Value is string s ? s : string.Empty;
    }

    public string ApplySound(string eventKey, string sourceWavPath)
    {
        if (!File.Exists(sourceWavPath))
        {
            throw new FileNotFoundException("WAV sound file not found.", sourceWavPath);
        }

        Directory.CreateDirectory(SoundsDirectory);
        var safeKey = eventKey.Replace('.', '_');
        var storedPath = Path.Combine(SoundsDirectory, $"{safeKey}.wav");
        if (!string.Equals(Path.GetFullPath(sourceWavPath), Path.GetFullPath(storedPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceWavPath, storedPath, overwrite: true);
        }

        var subKey = $"{SoundsSubKeyPrefix}{eventKey}\\.Current";
        RecordBaseline($"sound:{eventKey}", "HKCU", subKey, "");
        _registry.WriteValue("HKCU", subKey, "", storedPath, "String");

        _log.Info(nameof(CursorAndSoundService), $"Applied custom WAV for '{eventKey}': {storedPath}");
        return storedPath;
    }

    public void MuteSound(string eventKey)
    {
        var subKey = $"{SoundsSubKeyPrefix}{eventKey}\\.Current";
        RecordBaseline($"sound:{eventKey}", "HKCU", subKey, "");
        _registry.WriteValue("HKCU", subKey, "", string.Empty, "String");
        _log.Info(nameof(CursorAndSoundService), $"Muted Windows sound event '{eventKey}'.");
    }

    public void RestoreSound(string eventKey)
    {
        var subKey = $"{SoundsSubKeyPrefix}{eventKey}\\.Current";
        var baseline = _backupStore.GetBaseline($"sound:{eventKey}");
        if (baseline is not null && baseline.ExistedBefore && baseline.OriginalValueJson is not null)
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson) ?? string.Empty;
            _registry.WriteValue("HKCU", subKey, "", original, "String");
            _log.Info(nameof(CursorAndSoundService), $"Restored original sound for '{eventKey}'.");
        }
        else
        {
            _registry.DeleteValue("HKCU", subKey, "");
        }
    }

    public void PlayPreviewSound(string wavPath)
    {
        if (string.IsNullOrWhiteSpace(wavPath))
        {
            return;
        }

        var expanded = Environment.ExpandEnvironmentVariables(wavPath);
        if (!File.Exists(expanded))
        {
            return;
        }

        try
        {
            PlaySoundW(expanded, IntPtr.Zero, 0x00020001); // SND_FILENAME | SND_ASYNC
        }
        catch
        {
            // Ignore preview playback errors.
        }
    }

    private void RecordBaseline(string backupKey, string hive, string subKey, string valueName)
    {
        var snap = _registry.ReadValue(hive, subKey, valueName);
        var json = snap.Exists && snap.Value is not null
            ? JsonSerializer.Serialize(snap.Value.ToString())
            : null;

        _backupStore.RecordBaselineIfMissing(
            backupKey,
            new TweakBaselineEntry(
                Key: backupKey,
                Kind: "Registry",
                ExistedBefore: snap.Exists,
                OriginalValueJson: json,
                ValueKind: snap.ValueKind ?? "String",
                RecordedUtc: DateTime.UtcNow));
    }

    private static void RefreshSystemCursors()
    {
        try
        {
            SystemParametersInfoW(SpiSetCursors, 0, IntPtr.Zero, SpifSendChange);
        }
        catch
        {
            // Best-effort refresh.
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool PlaySoundW(string pszSound, IntPtr hmod, uint fdwSound);
}
