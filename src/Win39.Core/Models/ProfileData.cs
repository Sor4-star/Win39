using System;
using System.Collections.Generic;

namespace Win39.Core.Models;

public sealed record ProfileData(
    string SchemaVersion,
    string Name,
    DateTime CreatedUtc,
    string? SkinId,
    string? Language,
    List<string> AppIds,
    List<string> TweakIds,
    Dictionary<string, bool> PersonalizationStates);

public sealed record ProfileLoadResult(
    bool Success,
    ProfileData? Profile,
    IReadOnlyList<string> Warnings,
    string? ErrorMessage);
