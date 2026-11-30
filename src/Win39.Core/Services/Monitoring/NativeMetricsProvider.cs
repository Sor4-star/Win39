using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;

namespace Win39.Core.Services.Monitoring;

public sealed class NativeMetricsProvider : INativeMetricsProvider
{
    private const double BytesPerGb = 1024.0 * 1024.0 * 1024.0;
    private const double BytesPerMb = 1024.0 * 1024.0;

    private readonly Lock _sync = new();
    private bool _hasPreviousCpuTimes;
    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;

    private bool _hasPreviousNetSample;
    private long _prevBytesReceived;
    private long _prevBytesSent;
    private long _prevNetTimestamp;

    private Dictionary<int, (TimeSpan CpuTime, long Timestamp)> _prevProcessSamples = new();

    private string? _cachedGpuName;
    private double? _cachedCpuClockMhz;
    private double? _cachedGpuVramTotalMb;
    private bool _staticMetadataLoaded;

    public Task<HardwareSnapshot> SampleAsync(CancellationToken ct = default)
    {
        return Task.Run(async () =>
        {
            ct.ThrowIfCancellationRequested();

            EnsureStaticMetadata();

            if (!_hasPreviousCpuTimes)
            {
                TrySampleCpuUsage(out _);
                await Task.Delay(50, ct).ConfigureAwait(false);
            }

            var cpuUsage = TrySampleCpuUsage(out var sampledCpu) ? sampledCpu : 0.0;

            var (ramUsedGb, ramTotalGb) = SampleMemory();
            var disks = SampleDisks();
            var (netDownMbps, netUpMbps) = SampleNetwork();
            var topProcesses = SampleTopProcesses();

            return new HardwareSnapshot(
                CpuUsagePercent: Math.Round(cpuUsage, 1),
                CpuTempC: null,
                CpuClockMhz: _cachedCpuClockMhz,
                GpuName: _cachedGpuName ?? "Unknown GPU",
                GpuUsagePercent: null,
                GpuTempC: null,
                GpuVramUsedMb: null,
                GpuVramTotalMb: _cachedGpuVramTotalMb,
                RamUsedGb: Math.Round(ramUsedGb, 2),
                RamTotalGb: Math.Round(ramTotalGb, 2),
                Disks: disks,
                NetworkDownMbps: Math.Round(netDownMbps, 2),
                NetworkUpMbps: Math.Round(netUpMbps, 2),
                TopProcesses: topProcesses,
                IsPawnIoActive: false,
                ModeLabel: "Native User-Mode");
        }, ct);
    }

    public Task<HardwareInventory> GetInventoryAsync(CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            var cpu = QueryFirstWmiString("SELECT Name FROM Win32_Processor", "Name") ?? "Unknown CPU";
            var gpus = QueryWmiStrings("SELECT Name FROM Win32_VideoController", "Name");
            var gpu = gpus.Count > 0 ? string.Join(" / ", gpus) : "Unknown GPU";

            var boardManufacturer = QueryFirstWmiString("SELECT Manufacturer FROM Win32_BaseBoard", "Manufacturer");
            var boardProduct = QueryFirstWmiString("SELECT Product FROM Win32_BaseBoard", "Product");
            var motherboard = CombineNonEmpty(boardManufacturer, boardProduct) ?? "Unknown Motherboard";

            var biosManufacturer = QueryFirstWmiString("SELECT Manufacturer FROM Win32_BIOS", "Manufacturer");
            var biosVersion = QueryFirstWmiString("SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
            var bios = CombineNonEmpty(biosManufacturer, biosVersion) ?? "Unknown BIOS";

            var ramSummary = QueryRamSummary();
            var disks = QueryDiskInventory();
            var osBuild = QueryOsBuild();

            return new HardwareInventory(
                Cpu: cpu,
                Gpu: gpu,
                Motherboard: motherboard,
                Bios: bios,
                RamSummary: ramSummary,
                Disks: disks,
                OsBuild: osBuild);
        }, ct);
    }

    public void Dispose()
    {
        // No unmanaged handles are held open between samples.
    }

    private void EnsureStaticMetadata()
    {
        if (_staticMetadataLoaded)
        {
            return;
        }

        lock (_sync)
        {
            if (_staticMetadataLoaded)
            {
                return;
            }

            try
            {
                using var cpuSearcher = new ManagementObjectSearcher("SELECT MaxClockSpeed FROM Win32_Processor");
                using var cpuResults = cpuSearcher.Get();
                foreach (var obj in cpuResults)
                {
                    using (obj)
                    {
                        if (obj["MaxClockSpeed"] is not null &&
                            double.TryParse(obj["MaxClockSpeed"].ToString(), out var mhz) &&
                            double.IsFinite(mhz) && mhz > 0)
                        {
                            _cachedCpuClockMhz = mhz;
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Best-effort WMI metadata
            }

            try
            {
                using var gpuSearcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
                using var gpuResults = gpuSearcher.Get();
                foreach (var obj in gpuResults)
                {
                    using (obj)
                    {
                        var name = obj["Name"]?.ToString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            _cachedGpuName = name;
                        }

                        if (obj["AdapterRAM"] is not null &&
                            double.TryParse(obj["AdapterRAM"].ToString(), out var vramBytes) &&
                            double.IsFinite(vramBytes) && vramBytes > 0)
                        {
                            _cachedGpuVramTotalMb = Math.Round(vramBytes / BytesPerMb, 0);
                        }

                        if (_cachedGpuName is not null)
                        {
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Best-effort WMI metadata
            }

            _staticMetadataLoaded = true;
        }
    }

    private bool TrySampleCpuUsage(out double cpuPercent)
    {
        cpuPercent = 0.0;
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return false;
        }

        var idle = ToUInt64(idleFt);
        var kernel = ToUInt64(kernelFt);
        var user = ToUInt64(userFt);

        lock (_sync)
        {
            if (!_hasPreviousCpuTimes)
            {
                _prevIdleTime = idle;
                _prevKernelTime = kernel;
                _prevUserTime = user;
                _hasPreviousCpuTimes = true;
                return false;
            }

            var idleDelta = idle >= _prevIdleTime ? idle - _prevIdleTime : 0UL;
            var kernelDelta = kernel >= _prevKernelTime ? kernel - _prevKernelTime : 0UL;
            var userDelta = user >= _prevUserTime ? user - _prevUserTime : 0UL;

            _prevIdleTime = idle;
            _prevKernelTime = kernel;
            _prevUserTime = user;

            var total = kernelDelta + userDelta;
            if (total == 0UL)
            {
                return true;
            }

            var busy = total >= idleDelta ? total - idleDelta : 0UL;
            cpuPercent = Math.Clamp(busy * 100.0 / total, 0.0, 100.0);
            return true;
        }
    }

    private static (double UsedGb, double TotalGb) SampleMemory()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
        {
            return (0.0, 0.0);
        }

        var totalGb = status.ullTotalPhys / BytesPerGb;
        var availGb = status.ullAvailPhys / BytesPerGb;
        var usedGb = Math.Max(0.0, totalGb - availGb);
        return (usedGb, totalGb);
    }

    private static IReadOnlyList<DiskMetric> SampleDisks()
    {
        var ioByDrive = QueryDiskThroughputMbps();
        var results = new List<DiskMetric>();

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                    {
                        continue;
                    }

                    var driveKey = drive.Name.TrimEnd('\\');
                    ioByDrive.TryGetValue(driveKey, out var io);

                    results.Add(new DiskMetric(
                        Name: driveKey,
                        FreeGb: Math.Round(drive.AvailableFreeSpace / BytesPerGb, 1),
                        TotalGb: Math.Round(drive.TotalSize / BytesPerGb, 1),
                        ReadMbps: Math.Round(io.ReadMbps, 2),
                        WriteMbps: Math.Round(io.WriteMbps, 2),
                        TempC: null));
                }
                catch
                {
                    // Skip drives that become unavailable mid-enumeration.
                }
            }
        }
        catch
        {
            // Return whatever drives were collected.
        }

        return results;
    }

    private static Dictionary<string, (double ReadMbps, double WriteMbps)> QueryDiskThroughputMbps()
    {
        var map = new Dictionary<string, (double ReadMbps, double WriteMbps)>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, DiskReadBytesPersec, DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_LogicalDisk");
            using var results = searcher.Get();

            foreach (var obj in results)
            {
                using (obj)
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(name) || name.Equals("_Total", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var readBytes = double.TryParse(obj["DiskReadBytesPersec"]?.ToString(), out var r) && double.IsFinite(r)
                        ? Math.Max(0.0, r)
                        : 0.0;
                    var writeBytes = double.TryParse(obj["DiskWriteBytesPersec"]?.ToString(), out var w) && double.IsFinite(w)
                        ? Math.Max(0.0, w)
                        : 0.0;

                    map[name] = (readBytes / BytesPerMb, writeBytes / BytesPerMb);
                }
            }
        }
        catch
        {
            // WMI perf counters may be unavailable on some configurations; default to 0 MB/s.
        }

        return map;
    }

    private (double DownMbps, double UpMbps) SampleNetwork()
    {
        long totalReceived = 0;
        long totalSent = 0;

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                try
                {
                    var stats = nic.GetIPStatistics();
                    totalReceived += stats.BytesReceived;
                    totalSent += stats.BytesSent;
                }
                catch
                {
                    // Ignore transient adapter errors.
                }
            }
        }
        catch
        {
            return (0.0, 0.0);
        }

        var now = Stopwatch.GetTimestamp();

        lock (_sync)
        {
            if (!_hasPreviousNetSample)
            {
                _prevBytesReceived = totalReceived;
                _prevBytesSent = totalSent;
                _prevNetTimestamp = now;
                _hasPreviousNetSample = true;
                return (0.0, 0.0);
            }

            var elapsedSec = Stopwatch.GetElapsedTime(_prevNetTimestamp, now).TotalSeconds;
            var deltaRx = Math.Max(0L, totalReceived - _prevBytesReceived);
            var deltaTx = Math.Max(0L, totalSent - _prevBytesSent);

            _prevBytesReceived = totalReceived;
            _prevBytesSent = totalSent;
            _prevNetTimestamp = now;

            if (elapsedSec <= 0.001)
            {
                return (0.0, 0.0);
            }

            var downMbps = deltaRx * 8.0 / (elapsedSec * 1_000_000.0);
            var upMbps = deltaTx * 8.0 / (elapsedSec * 1_000_000.0);
            return (downMbps, upMbps);
        }
    }

    private IReadOnlyList<ProcessMetric> SampleTopProcesses()
    {
        var now = Stopwatch.GetTimestamp();
        var processorCount = Math.Max(1, Environment.ProcessorCount);
        var nextSamples = new Dictionary<int, (TimeSpan CpuTime, long Timestamp)>();
        var metrics = new List<ProcessMetric>();

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            return [];
        }

        lock (_sync)
        {
            foreach (var proc in processes)
            {
                try
                {
                    var pid = proc.Id;
                    if (pid == 0)
                    {
                        continue;
                    }

                    var name = proc.ProcessName;
                    var memMb = Math.Max(0.0, proc.WorkingSet64 / BytesPerMb);
                    var cpuPercent = 0.0;

                    try
                    {
                        var totalCpu = proc.TotalProcessorTime;
                        nextSamples[pid] = (totalCpu, now);

                        if (_prevProcessSamples.TryGetValue(pid, out var prev))
                        {
                            var elapsedMs = Stopwatch.GetElapsedTime(prev.Timestamp, now).TotalMilliseconds;
                            if (elapsedMs > 1.0)
                            {
                                var cpuDeltaMs = (totalCpu - prev.CpuTime).TotalMilliseconds;
                                if (cpuDeltaMs > 0)
                                {
                                    cpuPercent = Math.Clamp(cpuDeltaMs / (elapsedMs * processorCount) * 100.0, 0.0, 100.0);
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Protected system processes deny access to TotalProcessorTime.
                    }

                    metrics.Add(new ProcessMetric(
                        Pid: pid,
                        Name: name,
                        MemoryMb: Math.Round(memMb, 1),
                        CpuPercent: Math.Round(cpuPercent, 1)));
                }
                catch
                {
                    // Process may have exited during enumeration.
                }
                finally
                {
                    proc.Dispose();
                }
            }

            _prevProcessSamples = nextSamples;
        }

        return metrics
            .OrderByDescending(p => p.CpuPercent)
            .ThenByDescending(p => p.MemoryMb)
            .Take(10)
            .ToArray();
    }

    private static string QueryRamSummary()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Capacity, ConfiguredClockSpeed, Speed FROM Win32_PhysicalMemory");
            using var results = searcher.Get();

            var stickSizesGb = new List<double>();
            int? speedMhz = null;

            foreach (var obj in results)
            {
                using (obj)
                {
                    if (obj["Capacity"] is not null &&
                        double.TryParse(obj["Capacity"].ToString(), out var capBytes) &&
                        capBytes > 0)
                    {
                        stickSizesGb.Add(Math.Round(capBytes / BytesPerGb, 0));
                    }

                    if (speedMhz is null)
                    {
                        var rawSpeed = obj["ConfiguredClockSpeed"] ?? obj["Speed"];
                        if (rawSpeed is not null && int.TryParse(rawSpeed.ToString(), out var mhz) && mhz > 0)
                        {
                            speedMhz = mhz;
                        }
                    }
                }
            }

            if (stickSizesGb.Count > 0)
            {
                var totalGb = Math.Round(stickSizesGb.Sum(), 0);
                var speedPart = speedMhz.HasValue ? $" @ {speedMhz.Value} MHz" : string.Empty;
                return $"{totalGb:0} GB ({stickSizesGb.Count}x{stickSizesGb[0]:0} GB{speedPart})";
            }
        }
        catch
        {
            // Fallback to GlobalMemoryStatusEx below.
        }

        var (_, total) = SampleMemory();
        return total > 0 ? $"{Math.Round(total, 1):0.#} GB" : "Unknown RAM";
    }

    private static IReadOnlyList<string> QueryDiskInventory()
    {
        var disks = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model, Size, InterfaceType FROM Win32_DiskDrive");
            using var results = searcher.Get();
            foreach (var obj in results)
            {
                using (obj)
                {
                    var model = obj["Model"]?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(model))
                    {
                        continue;
                    }

                    var sizeLabel = string.Empty;
                    if (obj["Size"] is not null &&
                        double.TryParse(obj["Size"].ToString(), out var sizeBytes) &&
                        sizeBytes > 0)
                    {
                        sizeLabel = $" ({Math.Round(sizeBytes / BytesPerGb, 0):0} GB)";
                    }

                    var iface = obj["InterfaceType"]?.ToString()?.Trim();
                    var ifaceLabel = !string.IsNullOrWhiteSpace(iface) ? $" [{iface}]" : string.Empty;

                    disks.Add($"{model}{sizeLabel}{ifaceLabel}");
                }
            }
        }
        catch
        {
            // Best-effort WMI query.
        }

        return disks;
    }

    private static string QueryOsBuild()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem");
            using var results = searcher.Get();
            foreach (var obj in results)
            {
                using (obj)
                {
                    var caption = obj["Caption"]?.ToString()?.Trim();
                    var build = obj["BuildNumber"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(caption))
                    {
                        return !string.IsNullOrWhiteSpace(build)
                            ? $"{caption} (Build {build})"
                            : caption;
                    }
                }
            }
        }
        catch
        {
            // Fallback below.
        }

        return RuntimeInformation.OSDescription;
    }

    private static string? QueryFirstWmiString(string query, string propertyName)
    {
        var list = QueryWmiStrings(query, propertyName);
        return list.Count > 0 ? list[0] : null;
    }

    private static List<string> QueryWmiStrings(string query, string propertyName)
    {
        var values = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            using var results = searcher.Get();
            foreach (var obj in results)
            {
                using (obj)
                {
                    var val = obj[propertyName]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(val))
                    {
                        values.Add(val);
                    }
                }
            }
        }
        catch
        {
            // Best-effort WMI query.
        }

        return values;
    }

    private static string? CombineNonEmpty(params string?[] parts)
    {
        var filtered = parts
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .ToArray();
        return filtered.Length > 0 ? string.Join(" ", filtered) : null;
    }

    private static ulong ToUInt64(FILETIME ft) =>
        ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FILETIME lpIdleTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}
