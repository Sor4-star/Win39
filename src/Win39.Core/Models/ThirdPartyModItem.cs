namespace Win39.Core.Models;

public sealed record ThirdPartyModItem(
    string Id,
    string Name,
    string WingetId,
    string GitHubUrl,
    string DescriptionPt,
    string DescriptionEn,
    string CompatibilityWarningPt,
    string CompatibilityWarningEn);
