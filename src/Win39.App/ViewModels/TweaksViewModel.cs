using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.App.Resources;
using Win39.Core.Models;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.App.ViewModels;

public sealed partial class SelectableTweakItem : ObservableObject
{
    private readonly LocalizationManager _localization;

    public SelectableTweakItem(TweakItem item, LocalizationManager localization)
    {
        Item = item;
        _localization = localization;
    }

    public TweakItem Item { get; }
    public string Id => Item.Id;
    public string Category => Item.Category;
    public string RiskLevel => Item.RiskLevel;
    public bool IsReversible => Item.IsReversible;

    public string Name =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.NameEn
            : Item.NamePt;

    public string Description =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.DescriptionEn
            : Item.DescriptionPt;

    [ObservableProperty]
    private bool _isSelected;

    [ObservableProperty]
    private bool _isApplied;

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
    }
}

public sealed partial class TweaksViewModel : ObservableObject
{
    private readonly TweakCatalogService _catalog;
    private readonly TweakEngineService _engine;
    private readonly SettingsService _settingsService;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    private readonly List<SelectableTweakItem> _allTweaks = [];

    public TweaksViewModel(
        TweakCatalogService catalog,
        TweakEngineService engine,
        SettingsService settingsService,
        LocalizationManager localization,
        ILogService log)
    {
        _catalog = catalog;
        _engine = engine;
        _settingsService = settingsService;
        _localization = localization;
        _log = log;

        AutoCreateRestorePoint = _settingsService.Load().AutoCreateRestorePoint;

        Categories.Add("All");
        foreach (var tweak in _catalog.GetAllTweaks())
        {
            if (!Categories.Contains(tweak.Category))
            {
                Categories.Add(tweak.Category);
            }

            _allTweaks.Add(new SelectableTweakItem(tweak, _localization));
        }

        _localization.LanguageChanged += _ =>
        {
            foreach (var tweak in _allTweaks)
            {
                tweak.NotifyLanguageChanged();
            }
        };

        SelectedCategory = "All";
        ApplyFilter();
    }

    public ObservableCollection<string> Categories { get; } = [];
    public ObservableCollection<SelectableTweakItem> FilteredTweaks { get; } = [];

    [ObservableProperty]
    private string _selectedCategory = "All";

    [ObservableProperty]
    private bool _autoCreateRestorePoint = true;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    partial void OnSelectedCategoryChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        FilteredTweaks.Clear();
        var items = string.Equals(SelectedCategory, "All", StringComparison.OrdinalIgnoreCase)
            ? _allTweaks
            : _allTweaks.Where(t => string.Equals(t.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase));

        foreach (var item in items)
        {
            FilteredTweaks.Add(item);
        }
    }

    public IReadOnlyList<string> GetSelectedOrAppliedTweakIds() =>
        _allTweaks.Where(t => t.IsSelected || t.IsApplied).Select(t => t.Id).ToArray();

    [RelayCommand]
    public async Task DetectStatesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var states = await _engine.DetectStatesAsync();
            foreach (var tweak in _allTweaks)
            {
                var applied = states.TryGetValue(tweak.Id, out var isSet) && isSet;
                tweak.IsApplied = applied;
                tweak.IsSelected = applied;
            }

            StatusMessage = $"Detected {_allTweaks.Count(t => t.IsApplied)} active tweak(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectProfile(string? profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return;
        }

        var ids = _catalog.GetProfileTweakIds(profileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var tweak in _allTweaks)
        {
            tweak.IsSelected = ids.Contains(tweak.Id);
        }

        StatusMessage = $"Profile '{profileName}' selected ({ids.Count} tweaks).";
    }

    [RelayCommand]
    private async Task ApplySelectedAsync()
    {
        var ids = _allTweaks.Where(t => t.IsSelected).Select(t => t.Id).ToArray();
        if (ids.Length == 0 || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Applying {ids.Length} tweak(s)...";
        try
        {
            var result = await _engine.ApplyTweaksAsync(
                ids,
                createRestorePoint: AutoCreateRestorePoint,
                onLog: line => _log.Info("Tweaks", line));

            StatusMessage = $"Applied {result.Succeeded} tweak(s), {result.Failed} failed.";
        }
        finally
        {
            IsBusy = false;
        }

        await DetectStatesAsync();
    }

    [RelayCommand]
    private async Task RevertTweakAsync(SelectableTweakItem? item)
    {
        if (item is null || !item.IsReversible || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Reverting {item.Name}...";
        try
        {
            var ok = await _engine.RevertTweakAsync(item.Id, line => _log.Info("Tweaks", line));
            StatusMessage = ok ? $"Reverted '{item.Name}'." : $"Failed to revert '{item.Name}'.";
        }
        finally
        {
            IsBusy = false;
        }

        await DetectStatesAsync();
    }

    [RelayCommand]
    private async Task RestoreAllFromBackupAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Restoring all backed-up registry & service defaults...";
        try
        {
            var result = await _engine.RevertAllFromBackupAsync(line => _log.Info("Tweaks", line));
            StatusMessage = $"Restored {result.Succeeded} baseline entry(ies), {result.Failed} failed.";
        }
        finally
        {
            IsBusy = false;
        }

        await DetectStatesAsync();
    }
}
