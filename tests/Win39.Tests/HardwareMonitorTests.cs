using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Monitoring;
using Win39.Core.Services.System;
using Xunit;

namespace Win39.Tests;

public sealed class HardwareMonitorTests
{
    [Fact]
    public async Task HardwareMonitorService_UsesNativeModeWithoutInitializingKernelSensors_WhenPawnIoMissing()
    {
        var detector = new FakePawnIoDetector(installed: false);
        var nativeProvider = new FakeNativeMetricsProvider();
        var kernelProvider = new FakeKernelSensorProvider();
        var log = new LogService();
        var winget = new WingetService(new FakeCommandRunner(), log);

        using var service = new HardwareMonitorService(detector, nativeProvider, kernelProvider, winget, log);

        Assert.False(service.IsPawnIoInstalled);

        var snapshot = await service.SampleAsync();

        Assert.False(snapshot.IsPawnIoActive);
        Assert.True(double.IsFinite(snapshot.CpuUsagePercent));
        Assert.Equal(23.5, snapshot.CpuUsagePercent);
        Assert.Equal(0, kernelProvider.TryOpenCalls);
        Assert.Equal(0, kernelProvider.ReadSensorsCalls);
        Assert.Contains("Native", snapshot.ModeLabel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task HardwareMonitorService_FallsBackToNativeMode_WhenLibreHardwareThrowsHvciError()
    {
        var detector = new FakePawnIoDetector(installed: true);
        var nativeProvider = new FakeNativeMetricsProvider();
        var kernelProvider = new FakeKernelSensorProvider
        {
            ThrowOnTryOpen = new UnauthorizedAccessException("Blocked by HVCI / Memory Integrity.")
        };
        var log = new LogService();
        var winget = new WingetService(new FakeCommandRunner(), log);

        using var service = new HardwareMonitorService(detector, nativeProvider, kernelProvider, winget, log);

        var snapshot = await service.SampleAsync();

        Assert.False(snapshot.IsPawnIoActive);
        Assert.True(double.IsFinite(snapshot.CpuUsagePercent));
        Assert.True(double.IsFinite(snapshot.RamUsedGb));
        Assert.True(double.IsFinite(snapshot.RamTotalGb));
        Assert.Equal(23.5, snapshot.CpuUsagePercent);
        Assert.Equal(1, kernelProvider.TryOpenCalls);
        Assert.Contains(log.RecentEntries, e => e.Level == "WARN" && e.Message.Contains("HVCI", StringComparison.OrdinalIgnoreCase));

        // Subsequent sample should remain in native mode without re-throwing or re-opening
        var secondSnapshot = await service.SampleAsync();
        Assert.False(secondSnapshot.IsPawnIoActive);
        Assert.Equal(1, kernelProvider.TryOpenCalls);
    }

    [Fact]
    public void HardwareInventory_ToClipboardText_FormatsAllSpecsCleanly()
    {
        var inventory = new HardwareInventory(
            Cpu: "AMD Ryzen 7 7800X3D",
            Gpu: "NVIDIA GeForce RTX 4080 SUPER",
            Motherboard: "ASUS ROG STRIX B650E-F GAMING WIFI",
            Bios: "American Megatrends 2613 (2024-04-12)",
            RamSummary: "32 GB DDR5 (2x16 GB @ 6000 MT/s)",
            Disks: ["Samsung SSD 990 PRO 2TB (NVMe)", "WD_BLACK SN850X 1TB (NVMe)"],
            OsBuild: "Windows 11 Pro 24H2 (Build 26100)");

        var text = inventory.ToClipboardText();

        Assert.Contains("CPU: AMD Ryzen 7 7800X3D", text);
        Assert.Contains("GPU: NVIDIA GeForce RTX 4080 SUPER", text);
        Assert.Contains("Motherboard: ASUS ROG STRIX B650E-F GAMING WIFI", text);
        Assert.Contains("BIOS: American Megatrends 2613 (2024-04-12)", text);
        Assert.Contains("RAM: 32 GB DDR5 (2x16 GB @ 6000 MT/s)", text);
        Assert.Contains("Samsung SSD 990 PRO 2TB (NVMe)", text);
        Assert.Contains("WD_BLACK SN850X 1TB (NVMe)", text);
        Assert.Contains("OS: Windows 11 Pro 24H2 (Build 26100)", text);
    }

    [Fact]
    public async Task HardwareMonitorService_MergesKernelSensors_WhenPawnIoInstalledAndAvailable()
    {
        var detector = new FakePawnIoDetector(installed: true);
        var nativeProvider = new FakeNativeMetricsProvider();
        var kernelProvider = new FakeKernelSensorProvider
        {
            ReadingToReturn = new KernelSensorReading(
                CpuTempC: 58.4,
                CpuClockMhz: 4850.0,
                GpuName: "RTX 4080 SUPER",
                GpuUsagePercent: 42.0,
                GpuTempC: 49.5,
                GpuVramUsedMb: 4096.0,
                GpuVramTotalMb: 16384.0)
        };
        var log = new LogService();
        var winget = new WingetService(new FakeCommandRunner(), log);

        using var service = new HardwareMonitorService(detector, nativeProvider, kernelProvider, winget, log);

        var snapshot = await service.SampleAsync();

        Assert.True(snapshot.IsPawnIoActive);
        Assert.Equal(58.4, snapshot.CpuTempC);
        Assert.Equal(4850.0, snapshot.CpuClockMhz);
        Assert.Equal("RTX 4080 SUPER", snapshot.GpuName);
        Assert.Equal(42.0, snapshot.GpuUsagePercent);
        Assert.Equal(49.5, snapshot.GpuTempC);
        Assert.Equal(4096.0, snapshot.GpuVramUsedMb);
        Assert.Equal(16384.0, snapshot.GpuVramTotalMb);
        Assert.Equal(1, kernelProvider.TryOpenCalls);
        Assert.Equal(1, kernelProvider.ReadSensorsCalls);
    }

    [Fact]
    public async Task HardwareMonitorService_InstallPawnIoAsync_InstallsNamazsoPawnIoViaWinget()
    {
        var detector = new FakePawnIoDetector(installed: false);
        var nativeProvider = new FakeNativeMetricsProvider();
        var kernelProvider = new FakeKernelSensorProvider();
        var log = new LogService();
        var runner = new FakeCommandRunner();
        var winget = new WingetService(runner, log);

        using var service = new HardwareMonitorService(detector, nativeProvider, kernelProvider, winget, log);

        var logs = new List<string>();
        var ok = await service.InstallPawnIoAsync(msg => logs.Add(msg));

        Assert.True(ok);
        Assert.Contains(runner.Invocations, call =>
            call.FileName.Equals("winget", StringComparison.OrdinalIgnoreCase) &&
            call.Arguments.Contains("namazso.PawnIO", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HardwareMonitorService_SanitizesNonFiniteNativeMetrics()
    {
        var detector = new FakePawnIoDetector(installed: false);
        var nativeProvider = new FakeNativeMetricsProvider
        {
            SnapshotToReturn = new HardwareSnapshot(
                CpuUsagePercent: double.NaN,
                CpuTempC: double.PositiveInfinity,
                CpuClockMhz: double.NaN,
                GpuName: "Integrated GPU",
                GpuUsagePercent: double.NaN,
                GpuTempC: null,
                GpuVramUsedMb: double.NegativeInfinity,
                GpuVramTotalMb: 4096.0,
                RamUsedGb: double.NaN,
                RamTotalGb: 16.0,
                Disks: [new DiskMetric("C:", double.NaN, 500.0, double.PositiveInfinity, 0.0, double.NaN)],
                NetworkDownMbps: double.NaN,
                NetworkUpMbps: double.PositiveInfinity,
                TopProcesses: [new ProcessMetric(1234, "explorer", double.NaN, double.PositiveInfinity)],
                IsPawnIoActive: false,
                ModeLabel: "Native User-Mode")
        };
        var kernelProvider = new FakeKernelSensorProvider();
        var log = new LogService();
        var winget = new WingetService(new FakeCommandRunner(), log);

        using var service = new HardwareMonitorService(detector, nativeProvider, kernelProvider, winget, log);

        var snapshot = await service.SampleAsync();

        Assert.True(double.IsFinite(snapshot.CpuUsagePercent));
        Assert.Null(snapshot.CpuTempC);
        Assert.Null(snapshot.CpuClockMhz);
        Assert.Null(snapshot.GpuUsagePercent);
        Assert.Null(snapshot.GpuVramUsedMb);
        Assert.True(double.IsFinite(snapshot.RamUsedGb));
        Assert.True(double.IsFinite(snapshot.NetworkDownMbps));
        Assert.True(double.IsFinite(snapshot.NetworkUpMbps));
        Assert.True(double.IsFinite(snapshot.Disks[0].FreeGb));
        Assert.True(double.IsFinite(snapshot.Disks[0].ReadMbps));
        Assert.Null(snapshot.Disks[0].TempC);
        Assert.True(double.IsFinite(snapshot.TopProcesses[0].MemoryMb));
        Assert.True(double.IsFinite(snapshot.TopProcesses[0].CpuPercent));
    }

    private sealed class FakePawnIoDetector(bool installed) : IPawnIoDetector
    {
        public bool Installed { get; set; } = installed;
        public bool IsInstalled() => Installed;
    }

    private sealed class FakeNativeMetricsProvider : INativeMetricsProvider
    {
        public HardwareSnapshot SnapshotToReturn { get; set; } = new(
            CpuUsagePercent: 23.5,
            CpuTempC: null,
            CpuClockMhz: 3600.0,
            GpuName: "Microsoft Basic Display Adapter",
            GpuUsagePercent: null,
            GpuTempC: null,
            GpuVramUsedMb: null,
            GpuVramTotalMb: null,
            RamUsedGb: 12.4,
            RamTotalGb: 32.0,
            Disks: [new DiskMetric("C:", 120.5, 500.0, 12.3, 4.5, null)],
            NetworkDownMbps: 1.5,
            NetworkUpMbps: 0.4,
            TopProcesses: [new ProcessMetric(42, "pwsh", 150.0, 2.1)],
            IsPawnIoActive: false,
            ModeLabel: "Native User-Mode");

        public Task<HardwareSnapshot> SampleAsync(CancellationToken ct = default) =>
            Task.FromResult(SnapshotToReturn);

        public Task<HardwareInventory> GetInventoryAsync(CancellationToken ct = default) =>
            Task.FromResult(new HardwareInventory(
                Cpu: "Test CPU",
                Gpu: "Test GPU",
                Motherboard: "Test Board",
                Bios: "Test BIOS",
                RamSummary: "32 GB",
                Disks: ["Test Disk"],
                OsBuild: "Windows 11"));

        public void Dispose()
        {
        }
    }

    private sealed class FakeKernelSensorProvider : IKernelSensorProvider
    {
        public bool IsOpen { get; private set; }
        public int TryOpenCalls { get; private set; }
        public int ReadSensorsCalls { get; private set; }
        public Exception? ThrowOnTryOpen { get; set; }
        public Exception? ThrowOnRead { get; set; }
        public KernelSensorReading? ReadingToReturn { get; set; }

        public bool TryOpen()
        {
            TryOpenCalls++;
            if (ThrowOnTryOpen is not null)
            {
                throw ThrowOnTryOpen;
            }

            IsOpen = true;
            return true;
        }

        public KernelSensorReading? ReadSensors()
        {
            ReadSensorsCalls++;
            if (ThrowOnRead is not null)
            {
                throw ThrowOnRead;
            }

            return ReadingToReturn;
        }

        public void Close()
        {
            IsOpen = false;
        }

        public void Dispose()
        {
            Close();
        }
    }

    private sealed class FakeCommandRunner : ICommandRunner
    {
        public List<(string FileName, string Arguments)> Invocations { get; } = [];

        public Task<CommandResult> RunAsync(
            string fileName,
            string arguments,
            Action<string>? onOutput = null,
            CancellationToken ct = default)
        {
            Invocations.Add((fileName, arguments));
            onOutput?.Invoke("Successfully installed");
            return Task.FromResult(new CommandResult(0, "Successfully installed", string.Empty));
        }
    }
}
