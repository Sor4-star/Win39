using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Drivers;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class DriversServiceTests
{
    private sealed class FakeCommandRunner : ICommandRunner
    {
        private readonly Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>> _handler;

        public List<(string FileName, string Arguments)> Invocations { get; } = [];

        public FakeCommandRunner(Func<string, string, Action<string>?, CancellationToken, Task<CommandResult>> handler)
        {
            _handler = handler;
        }

        public Task<CommandResult> RunAsync(
            string fileName,
            string arguments,
            Action<string>? onOutput = null,
            CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            return _handler(fileName, arguments, onOutput, ct);
        }
    }

    [Fact]
    public void GpuAdvisorService_DetectsNvidiaAmdIntelAdapters_AndIgnoresBasicDisplayAdapter()
    {
        var advisor = new GpuAdvisorService();
        var adapters = new[]
        {
            "Microsoft Basic Display Adapter",
            "NVIDIA GeForce RTX 4070",
            "AMD Radeon RX 7800 XT",
            "Intel(R) UHD Graphics 770",
            "   "
        };

        var recommendations = advisor.AnalyzeAdapters(adapters);

        Assert.Equal(3, recommendations.Count);

        var nvidia = Assert.Single(recommendations, r => r.Vendor == "NVIDIA");
        Assert.Equal("NVIDIA GeForce RTX 4070", nvidia.DetectedAdapter);
        Assert.Equal("TechPowerUp.NVCleanstall", nvidia.WingetId);
        Assert.Equal("https://www.nvidia.com/Download/index.aspx", nvidia.OfficialUrl);
        Assert.False(string.IsNullOrWhiteSpace(nvidia.TitlePt));
        Assert.False(string.IsNullOrWhiteSpace(nvidia.TitleEn));

        var amd = Assert.Single(recommendations, r => r.Vendor == "AMD");
        Assert.Equal("AMD Radeon RX 7800 XT", amd.DetectedAdapter);
        Assert.Null(amd.WingetId);
        Assert.Equal("https://www.amd.com/en/support/download/drivers.html", amd.OfficialUrl);
        Assert.False(string.IsNullOrWhiteSpace(amd.TitlePt));
        Assert.False(string.IsNullOrWhiteSpace(amd.TitleEn));

        var intel = Assert.Single(recommendations, r => r.Vendor == "Intel");
        Assert.Equal("Intel(R) UHD Graphics 770", intel.DetectedAdapter);
        Assert.Equal("Intel.IntelDriverAndSupportAssistant", intel.WingetId);
        Assert.Equal("https://www.intel.com/content/www/us/en/support/detect.html", intel.OfficialUrl);
        Assert.False(string.IsNullOrWhiteSpace(intel.TitlePt));
        Assert.False(string.IsNullOrWhiteSpace(intel.TitleEn));
    }

    [Fact]
    public async Task DriverBackupService_ExportDriversAsync_InvokesPnpUtilWithQuotedTargetPath()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"win39-driver-export-{Guid.NewGuid():N}");
        var targetFolder = Path.Combine(tempRoot, "My Driver Backup");

        try
        {
            var log = new LogService();
            var runner = new FakeCommandRunner((_, _, onOut, _) =>
            {
                onOut?.Invoke("Exporting driver packages...");
                return Task.FromResult(new CommandResult(0, "Exported 42 driver packages.", ""));
            });

            var service = new DriverBackupService(runner, log);
            var logs = new List<string>();

            var result = await service.ExportDriversAsync(targetFolder, msg => logs.Add(msg));

            Assert.Equal(0, result.ExitCode);
            Assert.True(Directory.Exists(targetFolder), "ExportDriversAsync should create the target directory if missing.");

            var invocation = Assert.Single(runner.Invocations);
            Assert.Equal("pnputil", invocation.FileName);
            Assert.Equal($"/export-driver * \"{targetFolder}\"", invocation.Arguments);
            Assert.NotEmpty(logs);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task DriverBackupService_RestoreDriversAsync_ValidatesFolderContainsInfFilesBeforeRunningPnpUtil()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"win39-driver-restore-{Guid.NewGuid():N}");
        var missingFolder = Path.Combine(tempRoot, "does-not-exist");
        var emptyFolder = Path.Combine(tempRoot, "empty-backup");
        var validFolder = Path.Combine(tempRoot, "valid backup");
        var nestedDriverDir = Path.Combine(validFolder, "nv_dispig.inf_amd64_1234");

        try
        {
            Directory.CreateDirectory(emptyFolder);
            Directory.CreateDirectory(nestedDriverDir);
            await File.WriteAllTextAsync(Path.Combine(nestedDriverDir, "nv_dispig.inf"), "[Version]");

            var log = new LogService();
            var runner = new FakeCommandRunner((_, _, onOut, _) =>
            {
                onOut?.Invoke("Adding driver packages...");
                return Task.FromResult(new CommandResult(0, "Driver package added successfully.", ""));
            });

            var service = new DriverBackupService(runner, log);

            // 1. Missing directory should fail without invoking pnputil
            var missingResult = await service.RestoreDriversAsync(missingFolder);
            Assert.NotEqual(0, missingResult.ExitCode);
            Assert.False(string.IsNullOrWhiteSpace(missingResult.StandardError));
            Assert.Empty(runner.Invocations);

            // 2. Existing directory without .inf files should fail without invoking pnputil
            var emptyResult = await service.RestoreDriversAsync(emptyFolder);
            Assert.NotEqual(0, emptyResult.ExitCode);
            Assert.False(string.IsNullOrWhiteSpace(emptyResult.StandardError));
            Assert.Empty(runner.Invocations);

            // 3. Directory containing at least one .inf file should invoke pnputil
            var validResult = await service.RestoreDriversAsync(validFolder);
            Assert.Equal(0, validResult.ExitCode);

            var invocation = Assert.Single(runner.Invocations);
            Assert.Equal("pnputil", invocation.FileName);
            Assert.Equal($"/add-driver \"{Path.Combine(validFolder, "*.inf")}\" /subdirs /install", invocation.Arguments);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
