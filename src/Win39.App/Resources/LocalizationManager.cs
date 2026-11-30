using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using Win39.Core.Services.System;

namespace Win39.App.Resources;

public sealed class LocalizationManager
{
    private const string CultureMarkerKey = "Win39LocalizationCulture";

    private readonly ILogService? _log;
    private ResourceDictionary? _activeDictionary;

    public LocalizationManager(ILogService? log = null)
    {
        _log = log;
    }

    public string CurrentLanguage { get; private set; } = "pt-BR";

    public event Action<string>? LanguageChanged;

    public void ApplyLanguage(string cultureCode)
    {
        var normalized = NormalizeCulture(cultureCode);
        var uriPath = $"pack://application:,,,/Win39.App;component/Resources/Strings.{normalized}.xaml";
        var dictionary = new ResourceDictionary { Source = new Uri(uriPath, UriKind.Absolute) };

        if (Application.Current is not null)
        {
            var merged = Application.Current.Resources.MergedDictionaries;
            var existing = merged.FirstOrDefault(d => d.Contains(CultureMarkerKey));
            if (existing is not null)
            {
                var index = merged.IndexOf(existing);
                merged[index] = dictionary;
            }
            else
            {
                merged.Add(dictionary);
            }
        }

        _activeDictionary = dictionary;
        CurrentLanguage = normalized;

        var culture = new CultureInfo(normalized);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;

        _log?.Info(nameof(LocalizationManager), $"Applied UI language '{normalized}'.");
        LanguageChanged?.Invoke(normalized);
    }

    public string GetString(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        if (Application.Current?.TryFindResource(key) is string appString)
        {
            return appString;
        }

        if (_activeDictionary is not null && _activeDictionary.Contains(key) && _activeDictionary[key] is string dictString)
        {
            return dictString;
        }

        return key;
    }

    private static string NormalizeCulture(string? cultureCode)
    {
        if (!string.IsNullOrWhiteSpace(cultureCode) &&
            cultureCode.Trim().StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return "en-US";
        }

        return "pt-BR";
    }
}
