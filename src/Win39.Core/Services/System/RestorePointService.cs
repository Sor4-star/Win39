using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Win39.Core.Services.System;

public sealed class RestorePointService
{
    private const string LogSource = nameof(RestorePointService);
    private readonly ICommandRunner _runner;
    private readonly ILogService _log;

    public RestorePointService(ICommandRunner runner, ILogService log)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public async Task<bool> CreateRestorePointAsync(
        string description,
        Action<string>? onLog = null,
        CancellationToken ct = default)
    {
        var safeDescription = string.IsNullOrWhiteSpace(description)
            ? "Win39 Restore Point"
            : description.Trim();

        var escaped = safeDescription.Replace("'", "''", StringComparison.Ordinal);
        var command = $"Checkpoint-Computer -Description '{escaped}' -RestorePointType 'MODIFY_SETTINGS'";
        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encodedCommand}";

        onLog?.Invoke($"Creating Windows System Restore Point: {safeDescription}");
        _log.Info(LogSource, $"Creating System Restore Point '{safeDescription}'.");

        try
        {
            var result = await _runner.RunAsync("powershell.exe", arguments, onLog, ct).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                _log.Info(LogSource, $"System Restore Point '{safeDescription}' created successfully.");
                onLog?.Invoke("System Restore Point created successfully.");
                return true;
            }

            var detail = string.IsNullOrWhiteSpace(result.StandardError)
                ? result.StandardOutput
                : result.StandardError;
            _log.Warn(LogSource, $"System Restore Point creation failed (exit {result.ExitCode}): {detail.Trim()}");
            onLog?.Invoke($"System Restore Point skipped or failed (exit {result.ExitCode}).");
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, "Failed to invoke Checkpoint-Computer for restore point.", ex);
            onLog?.Invoke($"System Restore Point error: {ex.Message}");
            return false;
        }
    }
}
