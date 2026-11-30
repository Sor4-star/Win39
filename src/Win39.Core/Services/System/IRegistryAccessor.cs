using System.Collections.Generic;
using Win39.Core.Models;

namespace Win39.Core.Services.System;

public interface IRegistryAccessor
{
    RegistryValueSnapshot ReadValue(string hive, string subKey, string valueName);

    void WriteValue(string hive, string subKey, string valueName, object value, string valueKind);

    void DeleteValue(string hive, string subKey, string valueName);

    void DeleteKeyTree(string hive, string subKey);

    bool KeyExists(string hive, string subKey);

    void CreateKey(string hive, string subKey);

    IReadOnlyList<string> GetSubKeyNames(string hive, string subKey) => [];
}
