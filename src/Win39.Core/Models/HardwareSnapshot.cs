using System.Collections.Generic;
using System.Text;

namespace Win39.Core.Models;

public sealed record DiskMetric(
    string Name,
    double FreeGb,
    double TotalGb,
    double ReadMbps,
    double WriteMbps,
    double? TempC);

public sealed record ProcessMetric(
    int Pid,
    string Name,
    double MemoryMb,
    double CpuPercent);

public sealed record HardwareSnapshot(
    double CpuUsagePercent,
    double? CpuTempC,
    double? CpuClockMhz,
    string GpuName,
    double? GpuUsagePercent,
    double? GpuTempC,
    double? GpuVramUsedMb,
    double? GpuVramTotalMb,
    double RamUsedGb,
    double RamTotalGb,
    IReadOnlyList<DiskMetric> Disks,
    double NetworkDownMbps,
    double NetworkUpMbps,
    IReadOnlyList<ProcessMetric> TopProcesses,
    bool IsPawnIoActive,
    string ModeLabel);

public sealed record HardwareInventory(
    string Cpu,
    string Gpu,
    string Motherboard,
    string Bios,
    string RamSummary,
    IReadOnlyList<string> Disks,
    string OsBuild)
{
    public string ToClipboardText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"CPU: {Fallback(Cpu)}");
        sb.AppendLine($"GPU: {Fallback(Gpu)}");
        sb.AppendLine($"Motherboard: {Fallback(Motherboard)}");
        sb.AppendLine($"BIOS: {Fallback(Bios)}");
        sb.AppendLine($"RAM: {Fallback(RamSummary)}");

        if (Disks is { Count: > 0 })
        {
            sb.AppendLine("Disks:");
            foreach (var disk in Disks)
            {
                if (!string.IsNullOrWhiteSpace(disk))
                {
                    sb.AppendLine($"  - {disk.Trim()}");
                }
            }
        }
        else
        {
            sb.AppendLine("Disks: Unknown");
        }

        sb.Append($"OS: {Fallback(OsBuild)}");
        return sb.ToString();
    }

    private static string Fallback(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "Unknown" : value.Trim();
}
