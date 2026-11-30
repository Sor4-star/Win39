using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Drivers;

public sealed class DriverBackupService
{
    private const string LogSource = "DriverBackupService";

    private readonly ICommandRunner _runner;
    private readonly ILogService _log;

    public DriverBackupService(ICommandRunner runner, ILogService log)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(log);

        _runner = runner;
        _log = log;
    }

    public async Task<CommandResult> ExportDriversAsync(
        string targetFolder,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetFolder);

        var normalizedFolder = NormalizeFolderPath(targetFolder);
        Directory.CreateDirectory(normalizedFolder);

        var args = $"/export-driver * \"{normalizedFolder}\"";
        _log.Info(LogSource, $"Exporting installed third-party drivers to '{normalizedFolder}'...");
        onLog?.Invoke($"Exporting drivers to {normalizedFolder}...");

        var result = await _runner.RunAsync("pnputil", args, onLog, ct).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            _log.Info(LogSource, $"Driver export completed to '{normalizedFolder}'.");
        }
        else
        {
            _log.Warn(LogSource, $"Driver export exited with code {result.ExitCode}: {result.StandardError}");
        }

        return result;
    }

    public async Task<CommandResult> RestoreDriversAsync(
        string sourceFolder,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFolder);

        var normalizedFolder = NormalizeFolderPath(sourceFolder);
        if (!Directory.Exists(normalizedFolder))
        {
            var msg = $"Driver backup folder does not exist: {normalizedFolder}";
            _log.Warn(LogSource, msg);
            onLog?.Invoke(msg);
            return new CommandResult(-1, string.Empty, msg);
        }

        var hasInfFiles = Directory.EnumerateFiles(normalizedFolder, "*.inf", SearchOption.AllDirectories).Any();
        if (!hasInfFiles)
        {
            var msg = $"No driver (.inf) files found in backup folder: {normalizedFolder}";
            _log.Warn(LogSource, msg);
            onLog?.Invoke(msg);
            return new CommandResult(-1, string.Empty, msg);
        }

        var infPattern = Path.Combine(normalizedFolder, "*.inf");
        var args = $"/add-driver \"{infPattern}\" /subdirs /install";

        _log.Info(LogSource, $"Restoring drivers from '{normalizedFolder}'...");
        onLog?.Invoke($"Restoring drivers from {normalizedFolder}...");

        var result = await _runner.RunAsync("pnputil", args, onLog, ct).ConfigureAwait(false);
        if (result.ExitCode == 0)
        {
            _log.Info(LogSource, $"Driver restore completed from '{normalizedFolder}'.");
        }
        else
        {
            _log.Warn(LogSource, $"Driver restore exited with code {result.ExitCode}: {result.StandardError}");
        }

        return result;
    }

    private static string NormalizeFolderPath(string folderPath)
    {
        var trimmed = folderPath.Trim();
        var root = Path.GetPathRoot(trimmed);
        if (!string.IsNullOrEmpty(root) && string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
