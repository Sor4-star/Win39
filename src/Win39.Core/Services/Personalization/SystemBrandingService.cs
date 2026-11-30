using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Personalization;

public sealed record SystemBrandingSnapshot(
    string CpuName,
    string GpuName,
    string OemManufacturer,
    string OemModel,
    string OemSupportUrl,
    string OemLogoPath);

public sealed class SystemBrandingService
{
    public const string CpuSubKeyPrefix = @"HARDWARE\DESCRIPTION\System\CentralProcessor\";
    public const string GpuClassSubKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000";
    public const string OemSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\OEMInformation";
    public const string CpuLogonTaskName = "Win39-CpuBranding";

    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly ICommandRunner _runner;
    private readonly ILogService _log;

    public SystemBrandingService(
        IRegistryAccessor registry,
        TweakBackupStore backupStore,
        ICommandRunner runner,
        ILogService log)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public SystemBrandingSnapshot ReadCurrent()
    {
        var cpu = ReadString("HKLM", CpuSubKeyPrefix + "0", "ProcessorNameString");
        var gpu = ReadString("HKLM", GpuClassSubKey, "DriverDesc");
        var mfg = ReadString("HKLM", OemSubKey, "Manufacturer");
        var model = ReadString("HKLM", OemSubKey, "Model");
        var url = ReadString("HKLM", OemSubKey, "SupportURL");
        var logo = ReadString("HKLM", OemSubKey, "Logo");

        return new SystemBrandingSnapshot(cpu, gpu, mfg, model, url, logo);
    }

    public async Task SetCpuDisplayNameAsync(string newName, bool persistAtLogon = false, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("CPU display name cannot be empty.", nameof(newName));
        }

        var trimmed = newName.Trim();
        RecordBaseline("HKLM", CpuSubKeyPrefix + "0", "ProcessorNameString");

        var coreCount = Math.Max(1, Environment.ProcessorCount);
        for (var i = 0; i < coreCount; i++)
        {
            var subKey = CpuSubKeyPrefix + i;
            if (i == 0 || _registry.KeyExists("HKLM", subKey))
            {
                _registry.WriteValue("HKLM", subKey, "ProcessorNameString", trimmed, "String");
            }
        }

        if (persistAtLogon)
        {
            var escaped = trimmed.Replace("'", "''");
            var psScript = $"Get-ChildItem 'HKLM:\\HARDWARE\\DESCRIPTION\\System\\CentralProcessor' | ForEach-Object {{ Set-ItemProperty -Path $_.PSPath -Name 'ProcessorNameString' -Value '{escaped}' }}";
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            await _runner.RunAsync(
                "schtasks.exe",
                $"/Create /TN \"{CpuLogonTaskName}\" /SC ONLOGON /RL HIGHEST /F /TR \"powershell.exe -NoProfile -WindowStyle Hidden -EncodedCommand {encoded}\"",
                ct: ct).ConfigureAwait(false);
        }

        _log.Info(nameof(SystemBrandingService), $"Updated cosmetic CPU display name to '{trimmed}' (PersistAtLogon={persistAtLogon}).");
    }

    public async Task RestoreCpuDisplayNameAsync(CancellationToken ct = default)
    {
        await _runner.RunAsync("schtasks.exe", $"/Delete /TN \"{CpuLogonTaskName}\" /F", ct: ct).ConfigureAwait(false);

        var baseline = _backupStore.GetBaseline(BuildKey("HKLM", CpuSubKeyPrefix + "0", "ProcessorNameString"));
        if (baseline?.OriginalValueJson is not null)
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson);
            if (!string.IsNullOrWhiteSpace(original))
            {
                var coreCount = Math.Max(1, Environment.ProcessorCount);
                for (var i = 0; i < coreCount; i++)
                {
                    var subKey = CpuSubKeyPrefix + i;
                    if (i == 0 || _registry.KeyExists("HKLM", subKey))
                    {
                        _registry.WriteValue("HKLM", subKey, "ProcessorNameString", original, "String");
                    }
                }
            }
        }

        _log.Info(nameof(SystemBrandingService), "Restored CPU display name and removed logon task.");
    }

    public void SetGpuDisplayName(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("GPU display name cannot be empty.", nameof(newName));
        }

        var trimmed = newName.Trim();
        RecordBaseline("HKLM", GpuClassSubKey, "DriverDesc");
        _registry.WriteValue("HKLM", GpuClassSubKey, "DriverDesc", trimmed, "String");
        _log.Info(nameof(SystemBrandingService), $"Updated cosmetic GPU DriverDesc to '{trimmed}'.");
    }

    public void RestoreGpuDisplayName()
    {
        var baseline = _backupStore.GetBaseline(BuildKey("HKLM", GpuClassSubKey, "DriverDesc"));
        if (baseline?.OriginalValueJson is not null)
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson);
            if (!string.IsNullOrWhiteSpace(original))
            {
                _registry.WriteValue("HKLM", GpuClassSubKey, "DriverDesc", original, "String");
                _log.Info(nameof(SystemBrandingService), $"Restored original GPU DriverDesc '{original}'.");
            }
        }
    }

    public void SetOemInformation(string? manufacturer, string? model, string? supportUrl, string? logoBmpPath)
    {
        WriteOemField("Manufacturer", manufacturer);
        WriteOemField("Model", model);
        WriteOemField("SupportURL", supportUrl);
        WriteOemField("Logo", logoBmpPath);
        _log.Info(nameof(SystemBrandingService), "Updated Windows OEMInformation branding.");
    }

    public void RestoreOemInformation()
    {
        RestoreOemField("Manufacturer");
        RestoreOemField("Model");
        RestoreOemField("SupportURL");
        RestoreOemField("Logo");
        _log.Info(nameof(SystemBrandingService), "Restored Windows OEMInformation from backup.");
    }

    private void WriteOemField(string valueName, string? value)
    {
        if (value is null) return;
        RecordBaseline("HKLM", OemSubKey, valueName);
        if (string.IsNullOrWhiteSpace(value))
        {
            _registry.DeleteValue("HKLM", OemSubKey, valueName);
        }
        else
        {
            _registry.WriteValue("HKLM", OemSubKey, valueName, value.Trim(), "String");
        }
    }

    private void RestoreOemField(string valueName)
    {
        var baseline = _backupStore.GetBaseline(BuildKey("HKLM", OemSubKey, valueName));
        if (baseline is null) return;

        if (!baseline.ExistedBefore)
        {
            _registry.DeleteValue("HKLM", OemSubKey, valueName);
        }
        else if (baseline.OriginalValueJson is not null)
        {
            var original = JsonSerializer.Deserialize<string>(baseline.OriginalValueJson);
            if (original is not null)
            {
                _registry.WriteValue("HKLM", OemSubKey, valueName, original, "String");
            }
        }
    }

    private string ReadString(string hive, string subKey, string valueName)
    {
        var snap = _registry.ReadValue(hive, subKey, valueName);
        return snap.Exists && snap.Value is string s ? s : string.Empty;
    }

    private void RecordBaseline(string hive, string subKey, string valueName)
    {
        var snap = _registry.ReadValue(hive, subKey, valueName);
        var json = snap.Exists && snap.Value is not null
            ? JsonSerializer.Serialize(snap.Value.ToString())
            : null;

        _backupStore.RecordBaselineIfMissing(
            BuildKey(hive, subKey, valueName),
            new TweakBaselineEntry(
                Key: BuildKey(hive, subKey, valueName),
                Kind: "Registry",
                ExistedBefore: snap.Exists,
                OriginalValueJson: json,
                ValueKind: snap.ValueKind ?? "String",
                RecordedUtc: DateTime.UtcNow));
    }

    private static string BuildKey(string hive, string subKey, string valueName) =>
        $"branding:{hive}\\{subKey}::{valueName}";
}
