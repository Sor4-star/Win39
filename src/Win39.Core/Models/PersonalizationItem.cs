namespace Win39.Core.Models;

public sealed record PersonalizationItem(
    string Id,
    string NamePt,
    string NameEn,
    string DescriptionPt,
    string DescriptionEn,
    string Category,
    bool RequiresExplorerRestart);
