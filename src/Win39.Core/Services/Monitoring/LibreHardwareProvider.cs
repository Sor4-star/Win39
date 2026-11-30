using System;
using System.Collections.Generic;
using System.Linq;
using LibreHardwareMonitor.Hardware;

namespace Win39.Core.Services.Monitoring;

public sealed class LibreHardwareProvider : IKernelSensorProvider
{
    private readonly Lock _sync = new();
    private Computer? _computer;
    private bool _isOpen;

    public bool IsOpen
    {
        get
        {
            lock (_sync)
            {
                return _isOpen;
            }
        }
    }

    public bool TryOpen()
    {
        lock (_sync)
        {
            if (_isOpen && _computer is not null)
            {
                return true;
            }

            try
            {
                var computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsStorageEnabled = true,
                    IsMemoryEnabled = false,
                    IsNetworkEnabled = false,
                    IsMotherboardEnabled = false,
                    IsControllerEnabled = false
                };

                computer.Open();
                _computer = computer;
                _isOpen = true;
                return true;
            }
            catch (Exception)
            {
                CloseUnsafe();
                return false;
            }
        }
    }

    public KernelSensorReading? ReadSensors()
    {
        lock (_sync)
        {
            if (!_isOpen || _computer is null)
            {
                return null;
            }

            try
            {
                double? cpuTempC = null;
                double? cpuClockMhz = null;
                string? gpuName = null;
                double? gpuUsagePercent = null;
                double? gpuTempC = null;
                double? gpuVramUsedMb = null;
                double? gpuVramTotalMb = null;
                var diskTemps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                IHardware? primaryGpu = null;

                foreach (var hardware in _computer.Hardware)
                {
                    switch (hardware.HardwareType)
                    {
                        case HardwareType.Cpu:
                            UpdateHardwareRecursive(hardware);
                            ExtractCpuSensors(hardware, ref cpuTempC, ref cpuClockMhz);
                            break;

                        case HardwareType.GpuNvidia:
                        case HardwareType.GpuAmd:
                        case HardwareType.GpuIntel:
                            if (primaryGpu is null || GetGpuPriority(hardware) > GetGpuPriority(primaryGpu))
                            {
                                primaryGpu = hardware;
                            }
                            break;

                        case HardwareType.Storage:
                            UpdateHardwareRecursive(hardware);
                            ExtractStorageTemp(hardware, diskTemps);
                            break;
                    }
                }

                if (primaryGpu is not null)
                {
                    UpdateHardwareRecursive(primaryGpu);
                    ExtractGpuSensors(
                        primaryGpu,
                        out gpuName,
                        out gpuUsagePercent,
                        out gpuTempC,
                        out gpuVramUsedMb,
                        out gpuVramTotalMb);
                }

                return new KernelSensorReading(
                    CpuTempC: cpuTempC,
                    CpuClockMhz: cpuClockMhz,
                    GpuName: gpuName,
                    GpuUsagePercent: gpuUsagePercent,
                    GpuTempC: gpuTempC,
                    GpuVramUsedMb: gpuVramUsedMb,
                    GpuVramTotalMb: gpuVramTotalMb,
                    DiskTempsC: diskTemps.Count > 0 ? diskTemps : null);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public void Close()
    {
        lock (_sync)
        {
            CloseUnsafe();
        }
    }

    public void Dispose()
    {
        Close();
    }

    private void CloseUnsafe()
    {
        try
        {
            _computer?.Close();
        }
        catch
        {
            // Ignore shutdown errors from kernel hardware drivers.
        }
        finally
        {
            _computer = null;
            _isOpen = false;
        }
    }

    private static void UpdateHardwareRecursive(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware)
        {
            UpdateHardwareRecursive(sub);
        }
    }

    private static void ExtractCpuSensors(IHardware hardware, ref double? cpuTempC, ref double? cpuClockMhz)
    {
        var tempSensors = hardware.Sensors
            .Where(s => s.SensorType == SensorType.Temperature && IsFinite(s.Value))
            .ToArray();

        if (cpuTempC is null && tempSensors.Length > 0)
        {
            var preferred = tempSensors.FirstOrDefault(s =>
                s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase));

            var selected = preferred ?? tempSensors[0];
            cpuTempC = Math.Round((double)selected.Value!.Value, 1);
        }

        if (cpuClockMhz is null)
        {
            var clockValues = hardware.Sensors
                .Where(s => s.SensorType == SensorType.Clock &&
                            IsFinite(s.Value) &&
                            s.Value!.Value > 100f &&
                            !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                .Select(s => (double)s.Value!.Value)
                .ToArray();

            if (clockValues.Length > 0)
            {
                cpuClockMhz = Math.Round(clockValues.Max(), 0);
            }
        }
    }

    private static int GetGpuPriority(IHardware hardware)
    {
        var name = hardware.Name ?? string.Empty;

        return hardware.HardwareType switch
        {
            HardwareType.GpuNvidia => 3,
            HardwareType.GpuAmd => name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
                                   name.Contains("Integrated", StringComparison.OrdinalIgnoreCase)
                ? 1
                : 3,
            HardwareType.GpuIntel => name.Contains("Arc", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
            _ => 0
        };
    }

    private static void ExtractGpuSensors(
        IHardware hardware,
        out string? gpuName,
        out double? gpuUsagePercent,
        out double? gpuTempC,
        out double? gpuVramUsedMb,
        out double? gpuVramTotalMb)
    {
        gpuName = !string.IsNullOrWhiteSpace(hardware.Name) ? hardware.Name.Trim() : null;
        gpuUsagePercent = null;
        gpuTempC = null;
        gpuVramUsedMb = null;
        gpuVramTotalMb = null;

        var load = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Load &&
            IsFinite(s.Value) &&
            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            ?? hardware.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && IsFinite(s.Value));

        if (load?.Value is float loadVal)
        {
            gpuUsagePercent = Math.Round(Math.Clamp((double)loadVal, 0.0, 100.0), 1);
        }

        var temp = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Temperature &&
            IsFinite(s.Value) &&
            s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase))
            ?? hardware.Sensors.FirstOrDefault(s => s.SensorType == SensorType.Temperature && IsFinite(s.Value));

        if (temp?.Value is float tempVal)
        {
            gpuTempC = Math.Round((double)tempVal, 1);
        }

        var used = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.SmallData &&
            IsFinite(s.Value) &&
            s.Name.Contains("Memory Used", StringComparison.OrdinalIgnoreCase));

        if (used?.Value is float usedVal)
        {
            gpuVramUsedMb = Math.Round(Math.Max(0.0, (double)usedVal), 0);
        }

        var total = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.SmallData &&
            IsFinite(s.Value) &&
            s.Name.Contains("Memory Total", StringComparison.OrdinalIgnoreCase));

        if (total?.Value is float totalVal)
        {
            gpuVramTotalMb = Math.Round(Math.Max(0.0, (double)totalVal), 0);
        }
    }

    private static void ExtractStorageTemp(IHardware hardware, Dictionary<string, double> diskTemps)
    {
        var temp = hardware.Sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Temperature &&
            IsFinite(s.Value));

        if (temp?.Value is float v && !string.IsNullOrWhiteSpace(hardware.Name))
        {
            diskTemps[hardware.Name.Trim()] = Math.Round((double)v, 1);
        }
    }

    private static bool IsFinite(float? value) =>
        value.HasValue && float.IsFinite(value.Value);
}
