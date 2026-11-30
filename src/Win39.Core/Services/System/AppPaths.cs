using System;
using System.IO;

namespace Win39.Core.Services.System;

public sealed class AppPaths
{
    public const string PortableFlagFileName = "portable.flag";

    public AppPaths()
        : this(
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
    {
    }

    public AppPaths(string baseDirectory, string appDataDirectory)
        : this(baseDirectory, appDataDirectory, appDataDirectory)
    {
    }

    public AppPaths(string baseDirectory, string appDataDirectory, string commonAppDataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(appDataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(commonAppDataDirectory);

        var portableFlagPath = Path.Combine(baseDirectory, PortableFlagFileName);
        IsPortable = File.Exists(portableFlagPath);

        DataRoot = IsPortable
            ? Path.Combine(baseDirectory, "data")
            : Path.Combine(appDataDirectory, "Win39");

        SettingsFile = Path.Combine(DataRoot, "settings.json");
        BackupsDirectory = Path.Combine(DataRoot, "backups");
        ProtectedBackupsDirectory = IsPortable
            ? BackupsDirectory
            : Path.Combine(commonAppDataDirectory, "Win39", "backups");
        ProfilesDirectory = Path.Combine(DataRoot, "profiles");
        SkinsDirectory = Path.Combine(DataRoot, "skins");
        LogsDirectory = Path.Combine(DataRoot, "logs");
    }

    public bool IsPortable { get; }

    public string DataRoot { get; }

    public string SettingsFile { get; }

    public string BackupsDirectory { get; }

    public string ProtectedBackupsDirectory { get; }

    public string ProfilesDirectory { get; }

    public string SkinsDirectory { get; }

    public string LogsDirectory { get; }

    public static AppPaths CreateDefault() => new();

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(DataRoot);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(ProtectedBackupsDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(SkinsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
