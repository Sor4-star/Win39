using System;
using System.Collections.Generic;

namespace Win39.Core.Services.Monitoring;

public sealed record KernelSensorReading(
    double? CpuTempC,
    double? CpuClockMhz,
    string? GpuName,
    double? GpuUsagePercent,
    double? GpuTempC,
    double? GpuVramUsedMb,
    double? GpuVramTotalMb,
    IReadOnlyDictionary<string, double>? DiskTempsC = null);

public interface IKernelSensorProvider : IDisposable
{
    bool IsOpen { get; }

    bool TryOpen();

    KernelSensorReading? ReadSensors();

    void Close();
}
