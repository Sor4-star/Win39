using System.Collections.Generic;

namespace Win39.Core.Models;

public sealed record DriverUpdateItem(
    string UpdateId,
    string Title,
    string? DriverManufacturer,
    string? DriverModel,
    long MaxDownloadSizeBytes,
    bool RebootRequired);

public sealed record DriverInstallResult(
    bool Success,
    int InstalledCount,
    bool RebootRequired,
    IReadOnlyList<string> Messages);
