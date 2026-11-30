using System;
using System.Collections.Generic;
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

public sealed class WindowModService : IDisposable
{
    public const string MicaForEveryoneWingetId = "MicaForEveryone.MicaForEveryone";
    public const string DwmSubKey = @"Software\Microsoft\Windows\DWM";
    public const string DesktopSubKey = @"Control Panel\Desktop";
    public const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string ExplorerAdvancedSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    public const string AccentSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmColorDefault = unchecked((int)0xFFFFFFFF);

    private static readonly HashSet<string> ExcludedShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ForegroundStaging"
    };

    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly WingetService? _winget;
    private readonly ILogService _log;
    private readonly string _micaConfigPath;

    private CancellationTokenSource? _enforcerCts;
    private bool _disposed;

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

    public int ApplyDwmAccentColor(string hexRgb, bool showOnTitleBarsAndBorders)
    {
        if (!TryParseRgbHex(hexRgb, out var r, out var g, out var b))
        {
            throw new ArgumentException($"Invalid RGB hex color '{hexRgb}'. Expected #RRGGBB.", nameof(hexRgb));
        }

        // Disable Windows auto-colorization from wallpaper so custom accent sticks
        WriteTrackedDword("HKCU", DesktopSubKey, "AutoColorization", 0);
        WriteTrackedDword("HKCU", DwmSubKey, "AutoColorization", 0);

        // DWM AccentColor uses ABGR (0xAABBGGRR), ColorizationColor uses ARGB (0xAARRGGBB)
        var abgr = unchecked((int)(0xFF000000u | ((uint)b << 16) | ((uint)g << 8) | r));
        var argb = unchecked((int)(0xC4000000u | ((uint)r << 16) | ((uint)g << 8) | b));
        var startMenuAbgr = BuildShadeAbgr(r, g, b, -0.35);
        var palette = BuildAccentPalette(r, g, b);

        WriteTrackedBinary("HKCU", AccentSubKey, "AccentPalette", palette);
        WriteTrackedDword("HKCU", AccentSubKey, "StartColorMenu", startMenuAbgr);
        WriteTrackedDword("HKCU", AccentSubKey, "AccentColorMenu", abgr);

        WriteTrackedDword("HKCU", DwmSubKey, "AccentColor", abgr);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorizationColor", argb);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorizationAfterglow", argb);
        WriteTrackedDword("HKCU", DwmSubKey, "ColorPrevalence", showOnTitleBarsAndBorders ? 1 : 0);
        WriteTrackedDword("HKCU", PersonalizeSubKey, "ColorPrevalence", showOnTitleBarsAndBorders ? 1 : 0);

        BroadcastSettingChange();

        // Also update live border color on open top-level windows immediately
        var borderColorRef = showOnTitleBarsAndBorders
            ? unchecked((int)((uint)r | ((uint)g << 8) | ((uint)b << 16)))
            : DwmColorDefault;

        var updated = ApplyAttributeToOpenTopLevelWindows(hwnd =>
        {
            var color = borderColorRef;
            return DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref color, sizeof(int)) == 0;
        });

        _log.Info(nameof(WindowModService), $"Applied Windows 11 DWM accent {hexRgb} (TitleBars={showOnTitleBarsAndBorders}, LiveWindows={updated}).");
        return updated;
    }

    public void ApplyNativeWindowSettings(bool colorOnTitleBars, bool nativeTransparency, bool disableAeroShake, bool snapLayoutsEnabled)
    {
        WriteTrackedDword("HKCU", DwmSubKey, "ColorPrevalence", colorOnTitleBars ? 1 : 0);
        WriteTrackedDword("HKCU", PersonalizeSubKey, "ColorPrevalence", colorOnTitleBars ? 1 : 0);
        WriteTrackedDword("HKCU", PersonalizeSubKey, "EnableTransparency", nativeTransparency ? 1 : 0);
        WriteTrackedDword("HKCU", ExplorerAdvancedSubKey, "DisallowShaking", disableAeroShake ? 1 : 0);
        WriteTrackedDword("HKCU", ExplorerAdvancedSubKey, "EnableSnapBar", snapLayoutsEnabled ? 1 : 0);

        BroadcastSettingChange();
        _log.Info(nameof(WindowModService), "Updated native Windows 11 DWM/Window settings.");
    }

    public int ApplyLiveDwmToAllOpenWindows(string backdropType, string cornerPreference, string titleBarColor, string? borderHex = null)
    {
        var cornerValue = NormalizeChoice(cornerPreference, ["Default", "Square", "Rounded", "RoundedSmall"], "Rounded") switch
        {
            "Square" => 1,
            "Rounded" => 2,
            "RoundedSmall" => 3,
            _ => 0
        };

        var backdropValue = NormalizeChoice(backdropType, ["Default", "None", "Mica", "Acrylic", "Tabbed"], "Acrylic") switch
        {
            "None" => 1,
            "Mica" => 2,
            "Acrylic" => 3,
            "Tabbed" => 4,
            _ => 0
        };

        int? darkModeValue = NormalizeChoice(titleBarColor, ["Default", "System", "Light", "Dark"], "Dark") switch
        {
            "Dark" => 1,
            "Light" => 0,
            _ => null
        };

        int? borderColorRef = null;
        if (!string.IsNullOrWhiteSpace(borderHex) && TryParseRgbHex(borderHex, out var r, out var g, out var b))
        {
            borderColorRef = unchecked((int)((uint)r | ((uint)g << 8) | ((uint)b << 16)));
        }

        return ApplyAttributeToOpenTopLevelWindows(hwnd =>
        {
            var anyOk = false;
            var corner = cornerValue;
            if (DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)) == 0)
            {
                anyOk = true;
            }

            var backdrop = backdropValue;
            if (DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0)
            {
                anyOk = true;
            }

            if (darkModeValue.HasValue)
            {
                var dark = darkModeValue.Value;
                if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) == 0)
                {
                    anyOk = true;
                }
            }

            if (borderColorRef.HasValue)
            {
                var border = borderColorRef.Value;
                if (DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(int)) == 0)
                {
                    anyOk = true;
                }
            }

            return anyOk;
        });
    }

    public void StartLiveDwmEnforcer(string backdropType, string cornerPreference, string titleBarColor, string? borderHex = null)
    {
        StopLiveDwmEnforcer();
        if (_disposed) return;

        var cts = new CancellationTokenSource();
        _enforcerCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2.5));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    ApplyLiveDwmToAllOpenWindows(backdropType, cornerPreference, titleBarColor, borderHex);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped cleanly.
            }
        }, token);
    }

    public void StopLiveDwmEnforcer()
    {
        var cts = Interlocked.Exchange(ref _enforcerCts, null);
        if (cts is null) return;
        try { cts.Cancel(); }
        finally { cts.Dispose(); }
    }

    public int ResetAllOpenWindowsToDefault()
    {
        StopLiveDwmEnforcer();
        return ApplyAttributeToOpenTopLevelWindows(hwnd =>
        {
            var corner = 0;
            var backdrop = 0;
            var defColor = DwmColorDefault;
            var ok1 = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int)) == 0;
            var ok2 = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
            var ok3 = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref defColor, sizeof(int)) == 0;
            var ok4 = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref defColor, sizeof(int)) == 0;
            return ok1 || ok2 || ok3 || ok4;
        });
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
            foreach (var procName in new[] { "MicaForEveryone", "MicaForEveryone.App" })
            {
                var procs = Process.GetProcessesByName(procName);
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
            }

            Process.Start(new ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty
            });
            _log.Info(nameof(WindowModService), $"Restarted MicaForEveryone ({exe}).");
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WindowModService), $"Could not restart MicaForEveryone: {ex.Message}");
            return false;
        }
    }

    public bool OpenMicaForEveryoneApp()
    {
        var exe = FindMicaForEveryoneExe();
        if (exe is null) return false;

        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(WindowModService), $"Could not launch MicaForEveryone UI: {ex.Message}");
            return false;
        }
    }

    public static byte[] BuildAccentPalette(byte r, byte g, byte b)
    {
        // Windows 11 expects 8 RGBA entries (32 bytes) ordered lightest -> darkest, index 3 = base accent
        double[] adjustments = [0.55, 0.35, 0.18, 0.0, -0.18, -0.35, -0.52, -0.68];
        var palette = new byte[32];

        for (var i = 0; i < 8; i++)
        {
            var adj = adjustments[i];
            byte cr, cg, cb;
            if (adj >= 0)
            {
                cr = (byte)Math.Clamp(Math.Round(r + ((255 - r) * adj)), 0, 255);
                cg = (byte)Math.Clamp(Math.Round(g + ((255 - g) * adj)), 0, 255);
                cb = (byte)Math.Clamp(Math.Round(b + ((255 - b) * adj)), 0, 255);
            }
            else
            {
                var factor = 1.0 + adj;
                cr = (byte)Math.Clamp(Math.Round(r * factor), 0, 255);
                cg = (byte)Math.Clamp(Math.Round(g * factor), 0, 255);
                cb = (byte)Math.Clamp(Math.Round(b * factor), 0, 255);
            }

            var offset = i * 4;
            palette[offset] = cr;
            palette[offset + 1] = cg;
            palette[offset + 2] = cb;
            palette[offset + 3] = 0;
        }

        return palette;
    }

    private static int BuildShadeAbgr(byte r, byte g, byte b, double adjust)
    {
        var factor = Math.Clamp(1.0 + adjust, 0.0, 1.0);
        var sr = (byte)Math.Clamp(Math.Round(r * factor), 0, 255);
        var sg = (byte)Math.Clamp(Math.Round(g * factor), 0, 255);
        var sb = (byte)Math.Clamp(Math.Round(b * factor), 0, 255);
        return unchecked((int)(0xFF000000u | ((uint)sb << 16) | ((uint)sg << 8) | sr));
    }

    private static int ApplyAttributeToOpenTopLevelWindows(Func<IntPtr, bool> applyAction)
    {
        var updatedCount = 0;
        var classBuf = new StringBuilder(128);

        try
        {
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd) || GetWindowTextLengthW(hwnd) <= 0)
                {
                    return true;
                }

                classBuf.Clear();
                if (GetClassNameW(hwnd, classBuf, classBuf.Capacity) > 0 &&
                    ExcludedShellClasses.Contains(classBuf.ToString()))
                {
                    return true;
                }

                if (applyAction(hwnd))
                {
                    updatedCount++;
                }

                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Ignore non-interactive session enumeration errors.
        }

        return updatedCount;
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

    private void WriteTrackedBinary(string hive, string subKey, string valueName, byte[] value)
    {
        var key = $"winmod:{hive}\\{subKey}::{valueName}";
        var snap = _registry.ReadValue(hive, subKey, valueName);
        _backupStore.RecordBaselineIfMissing(
            key,
            new TweakBaselineEntry(
                key,
                "Registry",
                snap.Exists,
                snap.Exists && snap.Value is byte[] bytes ? Convert.ToBase64String(bytes) : null,
                "Binary",
                DateTime.UtcNow));

        _registry.WriteValue(hive, subKey, valueName, value, "Binary");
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
        if (clean.Length == 8) clean = clean[2..];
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
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var windowsApps = Path.Combine(localApp, "Microsoft", "WindowsApps");

        var candidates = new[]
        {
            Path.Combine(windowsApps, "mfe.exe"),
            Path.Combine(windowsApps, "MicaForEveryone.exe"),
            Path.Combine(pf, "Mica For Everyone", "MicaForEveryone.exe"),
            Path.Combine(localApp, "Programs", "Mica For Everyone", "MicaForEveryone.exe")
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
            SendMessageTimeoutW(new IntPtr(0xFFFF), 0x031A, IntPtr.Zero, string.Empty, 0x0002, 1000, out _); // WM_THEMECHANGED
        }
        catch
        {
            // Best-effort broadcast.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopLiveDwmEnforcer();
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
