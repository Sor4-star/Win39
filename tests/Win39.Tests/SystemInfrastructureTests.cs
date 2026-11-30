using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class SystemInfrastructureTests : IDisposable
{
    private readonly string _tempRoot;

    public SystemInfrastructureTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "Win39Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup for temporary test directories.
        }
    }

    [Fact]
    public void AppPaths_UsesPortableDirectory_WhenPortableFlagExists()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(appDataDir);
        File.WriteAllText(Path.Combine(baseDir, "portable.flag"), string.Empty);

        var paths = new AppPaths(baseDir, appDataDir);

        var expectedRoot = Path.Combine(baseDir, "data");
        Assert.True(paths.IsPortable);
        Assert.Equal(expectedRoot, paths.DataRoot);
        Assert.Equal(Path.Combine(expectedRoot, "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(expectedRoot, "backups"), paths.BackupsDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "profiles"), paths.ProfilesDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "skins"), paths.SkinsDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "logs"), paths.LogsDirectory);
    }

    [Fact]
    public void AppPaths_UsesAppData_WhenPortableFlagMissing()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(appDataDir);

        var paths = new AppPaths(baseDir, appDataDir);

        var expectedRoot = Path.Combine(appDataDir, "Win39");
        Assert.False(paths.IsPortable);
        Assert.Equal(expectedRoot, paths.DataRoot);
        Assert.Equal(Path.Combine(expectedRoot, "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(expectedRoot, "backups"), paths.BackupsDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "profiles"), paths.ProfilesDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "skins"), paths.SkinsDirectory);
        Assert.Equal(Path.Combine(expectedRoot, "logs"), paths.LogsDirectory);
    }

    [Fact]
    public void LogService_StoresEntriesAndRaisesEvent()
    {
        var baseDir = Path.Combine(_tempRoot, "app");
        var appDataDir = Path.Combine(_tempRoot, "appdata");
        Directory.CreateDirectory(baseDir);
        Directory.CreateDirectory(appDataDir);
        var paths = new AppPaths(baseDir, appDataDir);
        ILogService logService = new LogService(paths);

        var raised = new List<LogEntry>();
        logService.EntryAdded += entry => raised.Add(entry);

        logService.Info("Core", "Initialized");
        logService.Warn("Tweaks", "Registry key missing");
        logService.Error("Installer", "Install failed", new InvalidOperationException("Boom"));

        Assert.Equal(3, logService.RecentEntries.Count);
        Assert.Equal(3, raised.Count);

        Assert.Equal("INFO", logService.RecentEntries[0].Level);
        Assert.Equal("Core", logService.RecentEntries[0].Source);
        Assert.Equal("Initialized", logService.RecentEntries[0].Message);

        Assert.Equal("WARN", logService.RecentEntries[1].Level);
        Assert.Equal("Tweaks", logService.RecentEntries[1].Source);

        Assert.Equal("ERROR", logService.RecentEntries[2].Level);
        Assert.Contains("Install failed", logService.RecentEntries[2].Message);
        Assert.Contains("Boom", logService.RecentEntries[2].Message);
    }

    [Fact]
    public async Task CommandRunner_CapturesStandardOutputAndExitCode()
    {
        ICommandRunner runner = new CommandRunner();
        var streamedLines = new List<string>();

        var result = await runner.RunAsync(
            "cmd.exe",
            "/c echo hello-win39",
            line => streamedLines.Add(line));

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("hello-win39", result.StandardOutput);
        Assert.Equal(string.Empty, result.StandardError.Trim());
        Assert.Contains(streamedLines, line => line.Contains("hello-win39", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CommandRunner_SynchronizesOnOutputAcrossStdoutAndStderr()
    {
        ICommandRunner runner = new CommandRunner();
        var streamedLines = new List<string>();
        var concurrentOverlapDetected = false;
        var activeCallbacks = 0;

        const int pairCount = 40;
        var result = await runner.RunAsync(
            "cmd.exe",
            $"/c for /L %i in (1,1,{pairCount}) do @(echo out-%i & echo err-%i 1>&2)",
            line =>
            {
                if (Interlocked.Increment(ref activeCallbacks) > 1)
                {
                    concurrentOverlapDetected = true;
                }

                try
                {
                    // Non-thread-safe List<string>.Add plus brief yield to surface unsynchronized races.
                    Thread.SpinWait(200);
                    streamedLines.Add(line.Trim());
                }
                finally
                {
                    Interlocked.Decrement(ref activeCallbacks);
                }
            });

        Assert.Equal(0, result.ExitCode);
        Assert.False(concurrentOverlapDetected);
        Assert.Equal(pairCount * 2, streamedLines.Count);
        Assert.Contains("out-1", streamedLines);
        Assert.Contains($"out-{pairCount}", streamedLines);
        Assert.Contains("err-1", streamedLines);
        Assert.Contains($"err-{pairCount}", streamedLines);
    }

    [Fact]
    public void UacContextService_ReturnsContextInfoWithTokenUser()
    {
        var service = new UacContextService();

        var info = service.GetContextInfo();

        Assert.False(string.IsNullOrWhiteSpace(info.TokenUser));
    }
}
