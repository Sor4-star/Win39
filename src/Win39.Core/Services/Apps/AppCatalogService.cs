using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Win39.Core.Models;

namespace Win39.Core.Services.Apps;

public sealed class AppCatalogService
{
    private const string ResourceSuffix = "apps-catalog.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IReadOnlyList<AppItem> _apps;
    private readonly IReadOnlyList<string> _categories;

    public AppCatalogService()
    {
        _apps = LoadEmbeddedCatalog();
        _categories = _apps
            .Select(a => a.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public IReadOnlyList<AppItem> GetCuratedApps() => _apps;

    public IReadOnlyList<string> GetPresetAppIds(string presetName)
    {
        if (string.IsNullOrWhiteSpace(presetName))
        {
            return [];
        }

        return _apps
            .Where(a => a.Presets is not null &&
                        a.Presets.Any(p => string.Equals(p, presetName, StringComparison.OrdinalIgnoreCase)))
            .Select(a => a.Id)
            .ToArray();
    }

    public IReadOnlyList<string> GetCategories() => _categories;

    private static IReadOnlyList<AppItem> LoadEmbeddedCatalog()
    {
        var assembly = typeof(AppCatalogService).Assembly;
        var resourceName = assembly
            .GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(ResourceSuffix, StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new InvalidOperationException($"Embedded resource ending with '{ResourceSuffix}' was not found.");
        }

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Failed to open embedded resource '{resourceName}'.");

        var items = JsonSerializer.Deserialize<List<AppItem>>(stream, JsonOptions);
        return items is { Count: > 0 } ? items.AsReadOnly() : [];
    }
}
