using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Personalization;

public sealed record WindowModState(
    bool ColorOnTitleBars,
    bool NativeTransparency,
    bool DisableAeroShake,
    bool SnapLayoutsEnabled,
    string MicaBackdropType,
    string MicaCornerPreference,
    string MicaTitleBarColor,
    bool IsMicaForEveryoneInstalled);

public sealed class WindowModService
{
    public const string MicaForEveryoneWingetId = "MicaForEveryone.MicaForEveryone";
    public const string DwmSubKey = @"Software\Microsoft\Windows\DWM";
    public const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string ExplorerAdvancedSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string AccentSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly WingetService? _winget;
    private readonly ILogService _log;
    private readonly string _micaConfigPath;

    public WindowModService(
        IRegistryAccessor registry,
        TweakBackupStore backupStore,
        ILogService log,
        WingetService? winget = null,
        string? micaConfigPath = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _winget = winget;
        _micaConfigPath = string.IsNullOrWhiteSpace(micaConfigPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mica For Everyone", "MicaForEveryone.conf")
            : micaConfigPath;
    }

    public string MicaConfigPath => _micaConfigPath;

    public WindowModState ReadCurrentState()
    {
        var colorPrevalence = ReadDword("HKCU", DwmSubKey, "ColorPrevalence", 0) == 1;
        var transparency = ReadDword("HKCU", PersonalizeSubKey, "EnableTransparency", 1) == 1;
        var disableShake = ReadDword("HKCU", ExplorerAdvancedSubKey, "DisallowShaking", 0) == 1;
        var snapBar = ReadDword("HKCU", ExplorerAdvancedSubKey, "EnableSnapBar", 1) == 1;

        var (backdrop, corner, titleColor) = ParseMicaConfig();
        return new WindowModState(
            colorPrevalence,
            transparency,
            disableShake,
            snapBar,
            backdrop,
            corner,
            titleColor,
            FindMicaForEveryoneExe() is not null);
    }

    public void ApplyDwmAccentColor(string hexRgb, bool showOnTitleBarsAndBorders)
    {
        if (!TryParseRgbHex(hexRgb, out var r, out var g, out var b))
        {
            throw new ArgumentException($"Invalid RGB hex color '{hexRgb}'. Expected #RRGGBB.", nameof(hexRgb));
        }

        // DWM AccentColor uses ABGR (0xAABBGGRR), ColorizationColor uses ARGB (0xAARRGGBB)
        var abgr = unchecked((int)(0xFF000000u | ((uint)b << 16) | ((uint)g << 8) | r));
        var argb = unchecked((int)(0xC4000000u | ((uint)r << 16) | ((uint)g << 8) | b));

        WriteTrackedDword("HKCU", DwmSubKey, "AccentColor", abgr);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorizationColor", argb);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorizationAfterglow", argb);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorPrevalence", showOnTitleBarsAndBorders ? 1 : 0);
        WriteTrackedDword("HKCU", AccentSubKey, "AccentColorMenu", abgr);

        BroadcastSettingChange();
        _log.Info(nameof(WindowModService), $"Applied Windows DWM accent color {hexRgb} (TitleBars={showOnTitleBarsAndBorders}).");
    }

    public void ApplyNativeWindowSettings(bool colorOnTitleBars, bool nativeTransparency, bool disableAeroShake, bool snapLayoutsEnabled)
    {
        WriteTrackedDword("HKCU", DwmSubKey, "ColorPrevalence", colorOnTitleBars ? 1 : 0);
        WriteTrackedDword("HKCU", PersonalizeSubKey, "EnableTransparency", nativeTransparency ? 1 : 0);
        WriteTrackedDword("HKCU", ExplorerAdvancedSubKey, "DisallowShaking", disableAeroShake ? 1 : 0);
        WriteTrackedDword("HKCU", ExplorerAdvancedSubKey, "EnableSnapBar", snapLayoutsEnabled ? 1 : 0);

        BroadcastSettingChange();
        _log.Info(nameof(WindowModService), "Updated native Windows 11 DWM/Window settings.");
    }

    public void ApplyMicaForEveryoneConfig(string backdropType, string cornerPreference, string titleBarColor)
    {
        var backdrop = NormalizeChoice(backdropType, ["Default", "None", "Mica", "Acrylic", "Tabbed"], "Acrylic");
        var corner = NormalizeChoice(cornerPreference, ["Default", "Square", "Rounded", "RoundedSmall"], "Rounded");
        var title = NormalizeChoice(titleBarColor, ["Default", "System", "Light", "Dark"], "Dark");

        var dir = Path.GetDirectoryName(_micaConfigPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Backup existing MicaForEveryone.conf once
        var backupPath = _micaConfigPath + ".win39.bak";
        if (File.Exists(_micaConfigPath) && !File.Exists(backupPath))
        {
            File.Copy(_micaConfigPath, backupPath, overwrite: false);
        }

        var sb = new StringBuilder();
        sb.AppendLine("# Generated by Win39 — Window Glassmorphism & Corners Configuration");
        sb.AppendLine("Global {");
        sb.AppendLine($"  TitleBarColor = {title}");
        sb.AppendLine($"  BackdropPreference = {backdrop}");
        sb.AppendLine($"  CornerPreference = {corner}");
        sb.AppendLine("  ExtendFrameIntoClientArea = False");
        sb.AppendLine("  EnableBlurBehind = False");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Class: \"ConsoleWindowClass\" {");
        sb.AppendLine($"  TitleBarColor = {title}");
        sb.AppendLine($"  BackdropPreference = {backdrop}");
        sb.AppendLine($"  CornerPreference = {corner}");
        sb.AppendLine("  ExtendFrameIntoClientArea = True");
        sb.AppendLine("}");

        File.WriteAllText(_micaConfigPath, sb.ToString(), Encoding.UTF8);
        _log.Info(nameof(WindowModService), $"Wrote MicaForEveryone.conf (Backdrop={backdrop}, Corners={corner}, TitleBar={title}).");
    }

    public bool RestoreMicaForEveryoneConfig()
    {
        var backupPath = _micaConfigPath + ".win39.bak";
        if (!File.Exists(backupPath))
        {
            return false;
        }

        File.Copy(backupPath, _micaConfigPath, overwrite: true);
        _log.Info(nameof(WindowModService), "Restored original MicaForEveryone.conf from backup.");
        return true;
    }

    public async Task<bool> InstallMicaForEveryoneAsync(Action<string>? onLog = null, CancellationToken ct = default)
    {
        if (_winget is null) return false;
        var res = await _winget.InstallBatchAsync([MicaForEveryoneWingetId], onLog: onLog, ct: ct).ConfigureAwait(false);
        return res.Succeeded > 0 && res.Failed == 0;
    }

    public bool RestartMicaForEveryone()
    {
        var exe = FindMicaForEveryoneExe();
        if (exe is null) return false;

        try
        {
            var procs = Process.GetProcessesByName("MicaForEveryone");
            try
            {
                foreach (var p in procs)
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                }
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }

            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty
            });
            _log.Info(nameof(WindowModService), "Restarted MicaForEveryone.");
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WindowModService), $"Could not restart MicaForEveryone: {ex.Message}");
            return false;
        }
    }

    private (string Backdrop, string Corner, string TitleBar) ParseMicaConfig()
    {
        var backdrop = "Acrylic";
        var corner = "Rounded";
        var title = "Dark";

        if (!File.Exists(_micaConfigPath)) return (backdrop, corner, title);

        try
        {
            foreach (var line in File.ReadLines(_micaConfigPath))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("BackdropPreference", StringComparison.OrdinalIgnoreCase))
                    backdrop = ExtractConfigValue(trimmed, backdrop);
                else if (trimmed.StartsWith("CornerPreference", StringComparison.OrdinalIgnoreCase))
                    corner = ExtractConfigValue(trimmed, corner);
                else if (trimmed.StartsWith("TitleBarColor", StringComparison.OrdinalIgnoreCase))
                    title = ExtractConfigValue(trimmed, title);
            }
        }
        catch
        {
            // Keep defaults on read error.
        }

        return (backdrop, corner, title);
    }

    private static string ExtractConfigValue(string line, string fallback)
    {
        var idx = line.IndexOf('=');
        return idx >= 0 && idx + 1 < line.Length ? line[(idx + 1)..].Trim() : fallback;
    }

    private void WriteTrackedDword(string hive, string subKey, string valueName, int value)
    {
        var key = $"winmod:{hive}\\{subKey}::{valueName}";
        var snap = _registry.ReadValue(hive, subKey, valueName);
        _backupStore.RecordBaselineIfMissing(
            key,
            new TweakBaselineEntry(
                key,
                "Registry",
                snap.Exists,
                snap.Exists && snap.Value is not null ? JsonSerializer.Serialize(Convert.ToInt32(snap.Value, CultureInfo.InvariantCulture)) : null,
                "DWord",
                DateTime.UtcNow));

        _registry.WriteValue(hive, subKey, valueName, value, "DWord");
    }

    private int ReadDword(string hive, string subKey, string valueName, int fallback)
    {
        var snap = _registry.ReadValue(hive, subKey, valueName);
        if (!snap.Exists || snap.Value is null) return fallback;
        try { return Convert.ToInt32(snap.Value, CultureInfo.InvariantCulture); }
        catch { return fallback; }
    }

    public static bool TryParseRgbHex(string hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length == 8) clean = clean[2..]; // Strip alpha if #AARRGGBB
        if (clean.Length != 6) return false;

        return byte.TryParse(clean[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r) &&
               byte.TryParse(clean[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g) &&
               byte.TryParse(clean[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }

    private static string NormalizeChoice(string? value, string[] allowed, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        foreach (var item in allowed)
        {
            if (string.Equals(item, value.Trim(), StringComparison.OrdinalIgnoreCase)) return item;
        }

        return fallback;
    }

    private static string? FindMicaForEveryoneExe()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Mica For Everyone", "MicaForEveryone.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Mica For Everyone", "MicaForEveryone.exe")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static void BroadcastSettingChange()
    {
        try
        {
            SendMessageTimeoutW(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, "ImmersiveColorSet", 0x0002, 1000, out _);
        }
        catch
        {
            // Best-effort broadcast.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
