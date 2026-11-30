using System;

namespace Win39.Core.Models;

public sealed record RegistryValueSnapshot(
    bool Exists,
    object? Value,
    string? ValueKind);

public sealed record TweakBaselineEntry(
    string Key,
    string Kind,
    bool ExistedBefore,
    string? OriginalValueJson,
    string? ValueKind,
    DateTime RecordedUtc);

public sealed record TweakAction(
    string Kind,
    string? Hive = null,
    string? SubKey = null,
    string? ValueName = null,
    string? ValueKind = null,
    string? ApplyValue = null,
    string? RevertValue = null,
    string? PackagePattern = null,
    string? ServiceName = null,
    string? ApplyStartMode = null,
    string? RevertStartMode = null,
    string? PowerPlanGuid = null,
    string? CleanupTarget = null);

public sealed record TweakItem(
    string Id,
    string NamePt,
    string NameEn,
    string Category,
    string DescriptionPt,
    string DescriptionEn,
    string RiskLevel,
    bool RequiresAdmin,
    bool IsReversible,
    string[] Profiles,
    TweakAction[] Actions);
