using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Win39.Core.Services.System;

public sealed class ExplorerService
{
    private const string LogSource = nameof(ExplorerService);

    private readonly ILogService _log;

    public ExplorerService(ILogService log)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public async Task RestartExplorerAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _log.Info(LogSource, "Restarting Windows Explorer (explorer.exe)...");

        var processes = Process.GetProcessesByName("explorer");
        foreach (var process in processes)
        {
            using (process)
            {
                try
                {
                    process.Kill(entireProcessTree: false);
                    await process.WaitForExitAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.Warn(LogSource, $"Could not terminate explorer.exe (PID {process.Id}): {ex.Message}");
                }
            }
        }

        await Task.Delay(300, ct).ConfigureAwait(false);

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe")
            {
                UseShellExecute = true
            });
            _log.Info(LogSource, "Windows Explorer restarted successfully.");
        }
        catch (Exception ex)
        {
            _log.Error(LogSource, "Failed to restart explorer.exe.", ex);
            throw;
        }
    }
}
