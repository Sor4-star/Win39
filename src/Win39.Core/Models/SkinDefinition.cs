namespace Win39.Core.Models;

public sealed record SkinDefinition(
    string Id,
    string DisplayName,
    bool IsLightTheme,
    string BackgroundHex,
    string SurfaceHex,
    string CardHex,
    string BorderHex,
    string AccentPrimaryHex,
    string AccentSecondaryHex,
    string TextPrimaryHex,
    string TextSecondaryHex,
    bool IsBuiltIn);
