using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Win39.Core.Models;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Settings;

public sealed partial class SkinLoaderService
{
    public static readonly SkinDefinition ClassicMiku = new(
        Id: "classic-miku",
        DisplayName: "Classic Miku",
        IsLightTheme: false,
        BackgroundHex: "#CC0D131A",
        SurfaceHex: "#B8111B24",
        CardHex: "#99162430",
        BorderHex: "#5539C5BB",
        AccentPrimaryHex: "#39C5BB",
        AccentSecondaryHex: "#E12885",
        TextPrimaryHex: "#F0F8FA",
        TextSecondaryHex: "#A8C4CC",
        IsBuiltIn: true);

    public static readonly SkinDefinition SakuraMiku = new(
        Id: "sakura-miku",
        DisplayName: "Sakura Miku",
        IsLightTheme: true,
        BackgroundHex: "#D8FFF5F8",
        SurfaceHex: "#CCFFEBF2",
        CardHex: "#B8FFFFFF",
        BorderHex: "#66FF6B9D",
        AccentPrimaryHex: "#FF6B9D",
        AccentSecondaryHex: "#FFB7C5",
        TextPrimaryHex: "#2D1B24",
        TextSecondaryHex: "#6E4B5B",
        IsBuiltIn: true);

    public static readonly SkinDefinition SnowMiku = new(
        Id: "snow-miku",
        DisplayName: "Snow Miku",
        IsLightTheme: false,
        BackgroundHex: "#CC0C1726",
        SurfaceHex: "#B8122238",
        CardHex: "#99182D47",
        BorderHex: "#557EC8E3",
        AccentPrimaryHex: "#7EC8E3",
        AccentSecondaryHex: "#E0F7FA",
        TextPrimaryHex: "#F0F9FF",
        TextSecondaryHex: "#A6C8DC",
        IsBuiltIn: true);

    private static readonly SkinDefinition[] BuiltInSkins = [ClassicMiku, SakuraMiku, SnowMiku];

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly AppPaths _paths;
    private readonly ILogService _log;

    public SkinLoaderService(AppPaths paths, ILogService log)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public IReadOnlyList<SkinDefinition> LoadAllSkins()
    {
        var skins = new List<SkinDefinition>(BuiltInSkins);
        var seenIds = new HashSet<string>(
            BuiltInSkins.Select(s => s.Id),
            StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(_paths.SkinsDirectory))
        {
            return skins;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(_paths.SkinsDirectory, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn(nameof(SkinLoaderService), $"Unable to enumerate custom skins in '{_paths.SkinsDirectory}': {ex.Message}");
            return skins;
        }

        foreach (var file in files)
        {
            var custom = TryLoadCustomSkin(file, seenIds);
            if (custom is not null)
            {
                seenIds.Add(custom.Id);
                skins.Add(custom);
            }
        }

        return skins;
    }

    public SkinDefinition GetByIdOrDefault(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return ClassicMiku;
        }

        var skins = LoadAllSkins();
        return skins.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? ClassicMiku;
    }

    public static bool IsValidHexColor(string? value)
    {
        return !string.IsNullOrWhiteSpace(value) && HexColorRegex().IsMatch(value.Trim());
    }

    private SkinDefinition? TryLoadCustomSkin(string filePath, HashSet<string> seenIds)
    {
        var fileName = Path.GetFileName(filePath);
        CustomSkinDto? dto;
        try
        {
            var json = File.ReadAllText(filePath);
            dto = JsonSerializer.Deserialize<CustomSkinDto>(json, SerializerOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Warn(nameof(SkinLoaderService), $"Skipping corrupt custom skin '{fileName}': {ex.Message}");
            return null;
        }

        if (dto is null)
        {
            _log.Warn(nameof(SkinLoaderService), $"Skipping empty custom skin '{fileName}'.");
            return null;
        }

        var id = dto.Id?.Trim();
        var displayName = dto.DisplayName?.Trim();

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(displayName))
        {
            _log.Warn(nameof(SkinLoaderService), $"Skipping custom skin '{fileName}': Id and DisplayName are required.");
            return null;
        }

        if (seenIds.Contains(id))
        {
            _log.Warn(nameof(SkinLoaderService), $"Skipping custom skin '{fileName}': duplicate skin Id '{id}'.");
            return null;
        }

        if (!IsValidHexColor(dto.BackgroundHex) ||
            !IsValidHexColor(dto.SurfaceHex) ||
            !IsValidHexColor(dto.CardHex) ||
            !IsValidHexColor(dto.BorderHex) ||
            !IsValidHexColor(dto.AccentPrimaryHex) ||
            !IsValidHexColor(dto.AccentSecondaryHex) ||
            !IsValidHexColor(dto.TextPrimaryHex) ||
            !IsValidHexColor(dto.TextSecondaryHex))
        {
            _log.Warn(nameof(SkinLoaderService), $"Skipping custom skin '{fileName}' (Id='{id}'): one or more color fields are not valid #RRGGBB or #AARRGGBB hex values.");
            return null;
        }

        return new SkinDefinition(
            Id: id,
            DisplayName: displayName,
            IsLightTheme: dto.IsLightTheme,
            BackgroundHex: dto.BackgroundHex!.Trim(),
            SurfaceHex: dto.SurfaceHex!.Trim(),
            CardHex: dto.CardHex!.Trim(),
            BorderHex: dto.BorderHex!.Trim(),
            AccentPrimaryHex: dto.AccentPrimaryHex!.Trim(),
            AccentSecondaryHex: dto.AccentSecondaryHex!.Trim(),
            TextPrimaryHex: dto.TextPrimaryHex!.Trim(),
            TextSecondaryHex: dto.TextSecondaryHex!.Trim(),
            IsBuiltIn: false);
    }

    [GeneratedRegex("^#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    private sealed class CustomSkinDto
    {
        public string? Id { get; set; }
        public string? DisplayName { get; set; }
        public bool IsLightTheme { get; set; }
        public string? BackgroundHex { get; set; }
        public string? SurfaceHex { get; set; }
        public string? CardHex { get; set; }
        public string? BorderHex { get; set; }
        public string? AccentPrimaryHex { get; set; }
        public string? AccentSecondaryHex { get; set; }
        public string? TextPrimaryHex { get; set; }
        public string? TextSecondaryHex { get; set; }
    }
}
