using System;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;
using Win39.Core.Models;

namespace Win39.Core.Services.System;

public sealed class WindowsRegistryAccessor : IRegistryAccessor
{
    public RegistryValueSnapshot ReadValue(string hive, string subKey, string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        using var key = root.OpenSubKey(subKey, writable: false);
        if (key is null)
        {
            return new RegistryValueSnapshot(false, null, null);
        }

        var existingNames = key.GetValueNames();
        var exists = existingNames.Any(n => string.Equals(n, valueName, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            return new RegistryValueSnapshot(false, null, null);
        }

        var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var kind = key.GetValueKind(valueName);
        return new RegistryValueSnapshot(true, value, kind.ToString());
    }

    public void WriteValue(string hive, string subKey, string valueName, object value, string valueKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);
        ArgumentNullException.ThrowIfNull(value);

        using var root = OpenRootKey(hive);
        using var key = root.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Unable to open or create registry key '{hive}\\{subKey}'.");

        var kind = ParseValueKind(valueKind);
        var coercedValue = CoerceValue(value, kind);
        key.SetValue(valueName, coercedValue, kind);
    }

    public void DeleteValue(string hive, string subKey, string valueName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        using var key = root.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public void DeleteKeyTree(string hive, string subKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
    }

    public bool KeyExists(string hive, string subKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key is not null;
    }

    public void CreateKey(string hive, string subKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        using var _ = root.CreateSubKey(subKey, writable: false);
    }

    public IReadOnlyList<string> GetSubKeyNames(string hive, string subKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hive);
        ArgumentException.ThrowIfNullOrWhiteSpace(subKey);

        using var root = OpenRootKey(hive);
        using var key = root.OpenSubKey(subKey, writable: false);
        return key is null ? [] : key.GetSubKeyNames();
    }

    private static RegistryKey OpenRootKey(string hive)
    {
        var normalized = hive.Trim().ToUpperInvariant();
        var regHive = normalized switch
        {
            "HKCU" or "HKEY_CURRENT_USER" => RegistryHive.CurrentUser,
            "HKLM" or "HKEY_LOCAL_MACHINE" => RegistryHive.LocalMachine,
            "HKCR" or "HKEY_CLASSES_ROOT" => RegistryHive.ClassesRoot,
            "HKU" or "HKEY_USERS" => RegistryHive.Users,
            _ => throw new ArgumentException($"Unsupported registry hive '{hive}'.", nameof(hive))
        };

        return RegistryKey.OpenBaseKey(regHive, RegistryView.Default);
    }

    private static RegistryValueKind ParseValueKind(string? valueKind)
    {
        if (string.IsNullOrWhiteSpace(valueKind))
        {
            return RegistryValueKind.String;
        }

        return valueKind.Trim().ToUpperInvariant() switch
        {
            "DWORD" or "REG_DWORD" => RegistryValueKind.DWord,
            "QWORD" or "REG_QWORD" => RegistryValueKind.QWord,
            "STRING" or "REG_SZ" => RegistryValueKind.String,
            "EXPANDSTRING" or "REG_EXPAND_SZ" => RegistryValueKind.ExpandString,
            "MULTISTRING" or "REG_MULTI_SZ" => RegistryValueKind.MultiString,
            "BINARY" or "REG_BINARY" => RegistryValueKind.Binary,
            _ => throw new ArgumentException($"Unsupported registry value kind '{valueKind}'.", nameof(valueKind))
        };
    }

    private static object CoerceValue(object value, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.DWord => Convert.ToInt32(value, CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture),
        RegistryValueKind.String or RegistryValueKind.ExpandString => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
        RegistryValueKind.MultiString => value as string[] ?? [Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty],
        RegistryValueKind.Binary => value as byte[] ?? throw new ArgumentException("Binary registry value must be a byte[].", nameof(value)),
        _ => value
    };
}
