namespace Win39.Core.Models;

public sealed record GpuRecommendation(
    string Vendor,
    string DetectedAdapter,
    string TitlePt,
    string TitleEn,
    string? WingetId,
    string OfficialUrl);
