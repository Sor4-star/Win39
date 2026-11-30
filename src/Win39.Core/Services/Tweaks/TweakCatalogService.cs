using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Win39.Core.Models;

namespace Win39.Core.Services.Tweaks;

public sealed class TweakCatalogService
{
    private const string ResourceSuffix = "tweaks-catalog.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IReadOnlyList<TweakItem> _tweaks;
    private readonly Dictionary<string, TweakItem> _byId;

    public TweakCatalogService()
    {
        _tweaks = LoadEmbeddedCatalog();
        _byId = _tweaks.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<TweakItem> GetAllTweaks() => _tweaks;

    public IReadOnlyList<string> GetProfileTweakIds(string profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return [];
        }

        return _tweaks
            .Where(t => t.Profiles is not null &&
                        t.Profiles.Any(p => string.Equals(p, profileName, StringComparison.OrdinalIgnoreCase)))
            .Select(t => t.Id)
            .ToArray();
    }

    public TweakItem? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _byId.TryGetValue(id, out var item) ? item : null;
    }

    private static IReadOnlyList<TweakItem> LoadEmbeddedCatalog()
    {
        var assembly = typeof(TweakCatalogService).Assembly;
        var resourceName = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(ResourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new InvalidOperationException($"Embedded resource ending with '{ResourceSuffix}' was not found.");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Failed to open embedded resource '{resourceName}'.");

        var items = JsonSerializer.Deserialize<List<TweakItem>>(stream, JsonOptions);
        return items is { Count: > 0 } ? items.AsReadOnly() : [];
    }
}
