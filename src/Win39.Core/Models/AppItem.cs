using System.Collections.Generic;

namespace Win39.Core.Models;

public sealed record AppItem(
    string Id,
    string Name,
    string Category,
    string DescriptionPt,
    string DescriptionEn,
    string[] Presets,
    string? InstalledVersion = null,
    string? AvailableVersion = null);

public sealed record WingetPackageRow(
    string Name,
    string Id,
    string Version,
    string? AvailableVersion = null,
    string? Source = null);

public sealed record WingetStatus(
    bool IsAvailable,
    string? Version,
    string? Message);

public sealed record BatchProgress(
    int Completed,
    int Total,
    string CurrentItem,
    string Status);

public sealed record BatchOperationResult(
    int Succeeded,
    int Failed,
    IReadOnlyList<string> FailedItems,
    IReadOnlyList<string> Messages);
