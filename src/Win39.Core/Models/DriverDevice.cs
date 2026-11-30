namespace Win39.Core.Models;

public sealed record DriverDevice(
    string DeviceId,
    string Name,
    string DeviceClass,
    string Manufacturer,
    string? DriverVersion,
    string? DriverDate,
    int ConfigManagerErrorCode,
    bool HasError);
