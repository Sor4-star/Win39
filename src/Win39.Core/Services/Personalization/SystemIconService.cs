using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Win39.Core.Models;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Personalization;

public sealed record SystemIconTarget(
    string Id,
    string NamePt,
    string NameEn,
    string Hive,
    string SubKey,
    string ValueName,
    string DefaultIconFallback);

public sealed class SystemIconService
{
    private const uint ShcneAssocChanged = 0x08000000;
    private const uint ShcnfIdList = 0x0000;

    private static readonly SystemIconTarget[] Targets =
    [
        new("this-pc", "Este Computador", "This PC", "HKCU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\DefaultIcon",
            "", @"%SystemRoot%\System32\imageres.dll,-109"),
        new("recycle-empty", "Lixeira (Vazia)", "Recycle Bin (Empty)", "HKCU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon",
            "empty", @"%SystemRoot%\System32\imageres.dll,-55"),
        new("recycle-full", "Lixeira (Cheia)", "Recycle Bin (Full)", "HKCU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon",
            "full", @"%SystemRoot%\System32\imageres.dll,-54"),
        new("user-files", "Arquivos do Usuário", "User's Files", "HKCU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{59031A47-3F72-44A7-89C5-5595FE6B30EE}\DefaultIcon",
            "", @"%SystemRoot%\System32\imageres.dll,-123"),
        new("network", "Rede", "Network", "HKCU",
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}\DefaultIcon",
            "", @"%SystemRoot%\System32\imageres.dll,-25"),
        new("default-folder", "Ícone Padrão de Pastas", "Default Folder Icon", "HKLM",
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Shell Icons",
            "3", @"%SystemRoot%\System32\imageres.dll,-3")
    ];

    private readonly AppPaths _paths;
    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly ILogService _log;

    public SystemIconService(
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

    public string IconsDirectory => Path.Combine(_paths.DataRoot, "icons");

    public IReadOnlyList<SystemIconTarget> GetTargets() => Targets;

    public string GetCurrentIconPath(string targetId)
    {
        var target = FindTarget(targetId);
        var snap = _registry.ReadValue(target.Hive, target.SubKey, target.ValueName);
        return snap.Exists && snap.Value is string s && !string.IsNullOrWhiteSpace(s)
            ? s
            : target.DefaultIconFallback;
    }

    public string ApplyIconFromIcoFile(string targetId, string icoFilePath)
    {
        var target = FindTarget(targetId);
        if (!File.Exists(icoFilePath))
        {
            throw new FileNotFoundException("Icon file not found.", icoFilePath);
        }

        Directory.CreateDirectory(IconsDirectory);
        var storedPath = Path.Combine(IconsDirectory, $"{target.Id}.ico");
        if (!string.Equals(Path.GetFullPath(icoFilePath), Path.GetFullPath(storedPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(icoFilePath, storedPath, overwrite: true);
        }

        RecordBaseline(target);
        _registry.WriteValue(target.Hive, target.SubKey, target.ValueName, $"{storedPath},0", "String");
        RefreshShellIcons();
        _log.Info(nameof(SystemIconService), $"Applied custom icon for '{target.Id}': {storedPath}");
        return storedPath;
    }

    public string ApplyIconFromPngBytes(string targetId, byte[] pngBytes)
    {
        var target = FindTarget(targetId);
        if (pngBytes is null || pngBytes.Length == 0)
        {
            throw new ArgumentException("PNG bytes cannot be empty.", nameof(pngBytes));
        }

        Directory.CreateDirectory(IconsDirectory);
        var storedPath = Path.Combine(IconsDirectory, $"{target.Id}.ico");
        WritePngAsIco(pngBytes, storedPath);

        RecordBaseline(target);
        _registry.WriteValue(target.Hive, target.SubKey, target.ValueName, $"{storedPath},0", "String");
        RefreshShellIcons();
        _log.Info(nameof(SystemIconService), $"Converted & applied custom icon for '{target.Id}': {storedPath}");
        return storedPath;
    }

    public void RestoreIcon(string targetId)
    {
        var target = FindTarget(targetId);
        var key = BuildBackupKey(target);
        var baseline = _backupStore.GetBaseline(key);

        if (baseline is not null && baseline.ExistedBefore && !string.IsNullOrWhiteSpace(baseline.OriginalValueJson))
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson);
            if (!string.IsNullOrWhiteSpace(original))
            {
                _registry.WriteValue(target.Hive, target.SubKey, target.ValueName, original, "String");
            }
        }
        else if (string.Equals(target.Id, "default-folder", StringComparison.OrdinalIgnoreCase))
        {
            _registry.DeleteValue(target.Hive, target.SubKey, target.ValueName);
        }
        else
        {
            _registry.WriteValue(target.Hive, target.SubKey, target.ValueName, target.DefaultIconFallback, "String");
        }

        RefreshShellIcons();
        _log.Info(nameof(SystemIconService), $"Restored default icon for '{target.Id}'.");
    }

    public (string StoredMediaPath, string WindhawkStyleJson) StageStartButtonMedia(string sourceImageOrGifPath)
    {
        if (!File.Exists(sourceImageOrGifPath))
        {
            throw new FileNotFoundException("Start button image/GIF not found.", sourceImageOrGifPath);
        }

        Directory.CreateDirectory(IconsDirectory);
        var ext = Path.GetExtension(sourceImageOrGifPath);
        if (string.IsNullOrWhiteSpace(ext))
        {
            ext = ".png";
        }

        var storedPath = Path.Combine(IconsDirectory, $"start-logo{ext.ToLowerInvariant()}");
        if (!string.Equals(Path.GetFullPath(sourceImageOrGifPath), Path.GetFullPath(storedPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourceImageOrGifPath, storedPath, overwrite: true);
        }

        var uri = new Uri(storedPath).AbsoluteUri;
        var windhawkSnippet = $$"""
        {
          "controlStyles[0].target": "Taskbar.ExperienceToggleButton#LaunchListButton[AutomationProperties.AutomationId=StartButton] > Taskbar.TaskListButtonPanel > Microsoft.UI.Xaml.Controls.AnimatedVisualPlayer#Icon",
          "controlStyles[0].styles[0]": "Visibility=Collapsed",
          "controlStyles[1].target": "Taskbar.ExperienceToggleButton#LaunchListButton[AutomationProperties.AutomationId=StartButton] > Taskbar.TaskListButtonPanel",
          "controlStyles[1].styles[0]": "Background:=<ImageBrush ImageSource=\"{{uri}}\" Stretch=\"Uniform\" />"
        }
        """;

        _log.Info(nameof(SystemIconService), $"Staged Start button media at '{storedPath}'.");
        return (storedPath, windhawkSnippet);
    }

    public const string WindhawkTaskbarStylerSettingsSubKey =
        @"SOFTWARE\Windhawk\Engine\Mods\windows-11-taskbar-styler\Settings";

    public bool IsWindhawkTaskbarStylerInstalled() =>
        _registry.KeyExists("HKLM", @"SOFTWARE\Windhawk\Engine\Mods\windows-11-taskbar-styler");

    public bool ApplyStartButtonToWindhawk(string storedMediaPath)
    {
        if (!File.Exists(storedMediaPath))
        {
            throw new FileNotFoundException("Staged Start button media not found.", storedMediaPath);
        }

        var uri = new Uri(Path.GetFullPath(storedMediaPath)).AbsoluteUri;
        var entries = new (string Name, string Value)[]
        {
            ("controlStyles[0].target", "Taskbar.ExperienceToggleButton#LaunchListButton[AutomationProperties.AutomationId=StartButton] > Taskbar.TaskListButtonPanel > Microsoft.UI.Xaml.Controls.AnimatedVisualPlayer#Icon"),
            ("controlStyles[0].styles[0]", "Visibility=Collapsed"),
            ("controlStyles[1].target", "Taskbar.ExperienceToggleButton#LaunchListButton[AutomationProperties.AutomationId=StartButton] > Taskbar.TaskListButtonPanel"),
            ("controlStyles[1].styles[0]", $"Background:=<ImageBrush ImageSource=\"{uri}\" Stretch=\"Uniform\" />")
        };

        foreach (var (name, value) in entries)
        {
            var snap = _registry.ReadValue("HKLM", WindhawkTaskbarStylerSettingsSubKey, name);
            var key = $"windhawk-start:{name}";
            _backupStore.RecordBaselineIfMissing(
                key,
                new TweakBaselineEntry(
                    key,
                    "Registry",
                    snap.Exists,
                    snap.Exists && snap.Value is not null ? JsonSerializer.Serialize(snap.Value.ToString()) : null,
                    snap.ValueKind ?? "String",
                    DateTime.UtcNow));

            _registry.WriteValue("HKLM", WindhawkTaskbarStylerSettingsSubKey, name, value, "String");
        }

        _log.Info(nameof(SystemIconService), $"Applied Start button media directly to Windhawk Taskbar Styler ({uri}).");
        return IsWindhawkTaskbarStylerInstalled();
    }

    public void RestoreStartButtonInWindhawk()
    {
        string[] names =
        [
            "controlStyles[0].target",
            "controlStyles[0].styles[0]",
            "controlStyles[1].target",
            "controlStyles[1].styles[0]"
        ];

        foreach (var name in names)
        {
            var baseline = _backupStore.GetBaseline($"windhawk-start:{name}");
            if (baseline is not null && baseline.ExistedBefore && baseline.OriginalValueJson is not null)
            {
                var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson);
                if (original is not null)
                {
                    _registry.WriteValue("HKLM", WindhawkTaskbarStylerSettingsSubKey, name, original, "String");
                    continue;
                }
            }

            _registry.DeleteValue("HKLM", WindhawkTaskbarStylerSettingsSubKey, name);
        }

        _log.Info(nameof(SystemIconService), "Restored Start button settings in Windhawk Taskbar Styler.");
    }

    /// <summary>
    /// Writes a standard Vista+ PNG-in-ICO file (256x256, 32bpp).
    /// </summary>
    public static void WritePngAsIco(byte[] pngBytes, string outputIcoPath)
    {
        using var fs = File.Create(outputIcoPath);
        using var bw = new BinaryWriter(fs);

        // ICONDIR (6 bytes)
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type: ICO
        bw.Write((ushort)1); // Image count

        // ICONDIRENTRY (16 bytes)
        bw.Write((byte)0);   // Width (0 = 256)
        bw.Write((byte)0);   // Height (0 = 256)
        bw.Write((byte)0);   // Color palette
        bw.Write((byte)0);   // Reserved
        bw.Write((ushort)1); // Color planes
        bw.Write((ushort)32);// Bits per pixel
        bw.Write((uint)pngBytes.Length); // Image data size
        bw.Write((uint)22);  // Offset (6 + 16)

        // PNG payload
        bw.Write(pngBytes);
    }

    private void RecordBaseline(SystemIconTarget target)
    {
        var snap = _registry.ReadValue(target.Hive, target.SubKey, target.ValueName);
        var json = snap.Exists && snap.Value is not null
            ? JsonSerializer.Serialize(snap.Value.ToString())
            : null;

        _backupStore.RecordBaselineIfMissing(
            BuildBackupKey(target),
            new TweakBaselineEntry(
                Key: BuildBackupKey(target),
                Kind: "Registry",
                ExistedBefore: snap.Exists,
                OriginalValueJson: json,
                ValueKind: snap.ValueKind ?? "String",
                RecordedUtc: DateTime.UtcNow));
    }

    private static string BuildBackupKey(SystemIconTarget target) =>
        $"icon:{target.Hive}\\{target.SubKey}::{target.ValueName}";

    private static SystemIconTarget FindTarget(string id)
    {
        foreach (var t in Targets)
        {
            if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return t;
            }
        }

        throw new KeyNotFoundException($"Unknown icon target '{id}'.");
    }

    private static void RefreshShellIcons()
    {
        try
        {
            SHChangeNotify(ShcneAssocChanged, ShcnfIdList, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Best-effort shell notification.
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
