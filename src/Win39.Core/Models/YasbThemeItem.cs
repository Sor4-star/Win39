using System.Collections.Generic;

namespace Win39.Core.Models;

public sealed record YasbThemeItem(
    string Id,
    string Name,
    string Description,
    string Author,
    string PublishDate,
    string StyleUrl,
    string ConfigUrl,
    string ImageUrl,
    string? ReadmeUrl,
    IReadOnlyList<string> Widgets);

public sealed record YasbStatus(
    bool IsInstalled,
    bool IsRunning,
    string? ExecutablePath,
    string ConfigDirectory,
    bool HasConfigFiles,
    bool HasWin39Backup);
