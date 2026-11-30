using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.App.Resources;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class SelectableAppItem : ObservableObject
{
    public SelectableAppItem(AppItem item, LocalizationManager localization)
    {
        Item = item;
        _localization = localization;
    }

    private readonly LocalizationManager _localization;

    public AppItem Item { get; }
    public string Id => Item.Id;
    public string Name => Item.Name;
    public string Category => Item.Category;
    public string Description =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.DescriptionEn
            : Item.DescriptionPt;

    public string PresetsLabel => Item.Presets.Length > 0 ? string.Join(" · ", Item.Presets) : string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public void NotifyLanguageChanged() => OnPropertyChanged(nameof(Description));
}

public sealed partial class SelectableWingetRow : ObservableObject
{
    public SelectableWingetRow(WingetPackageRow row)
    {
        Row = row;
    }

    public WingetPackageRow Row { get; }
    public string Name => Row.Name;
    public string Id => Row.Id;
    public string Version => Row.Version;
    public string AvailableVersion => Row.AvailableVersion ?? "—";

    [ObservableProperty]
    private bool _isSelected;
}

public sealed partial class AppStoreViewModel : ObservableObject
{
    private readonly AppCatalogService _catalog;
    private readonly WingetService _winget;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    private readonly List<SelectableAppItem> _allCatalogItems = [];
    private CancellationTokenSource? _operationCts;

    public AppStoreViewModel(
        AppCatalogService catalog,
        WingetService winget,
        LocalizationManager localization,
        ILogService log)
    {
        _catalog = catalog;
        _winget = winget;
        _localization = localization;
        _log = log;

        Categories.Add("All");
        foreach (var cat in _catalog.GetCategories())
        {
            Categories.Add(cat);
        }

        foreach (var app in _catalog.GetCuratedApps())
        {
            var vm = new SelectableAppItem(app, _localization);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SelectableAppItem.IsSelected))
                {
                    OnPropertyChanged(nameof(SelectedCount));
                }
            };
            _allCatalogItems.Add(vm);
        }

        _localization.LanguageChanged += _ =>
        {
            foreach (var item in _allCatalogItems)
            {
                item.NotifyLanguageChanged();
            }
        };

        SelectedCategory = "All";
        ApplyCategoryFilter();
    }

    public ObservableCollection<string> Categories { get; } = [];
    public ObservableCollection<SelectableAppItem> FilteredApps { get; } = [];
    public ObservableCollection<SelectableWingetRow> SearchResults { get; } = [];
    public ObservableCollection<SelectableWingetRow> UpgradeRows { get; } = [];

    [ObservableProperty]
    private string _selectedCategory = "All";

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private bool _isWingetAvailable = true;

    [ObservableProperty]
    private string _wingetVersionText = "Checking Winget...";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _progressStatus = string.Empty;

    [ObservableProperty]
    private bool _hasSearchResults;

    public int SelectedCount => _allCatalogItems.Count(a => a.IsSelected) + SearchResults.Count(r => r.IsSelected);

    partial void OnSelectedCategoryChanged(string value) => ApplyCategoryFilter();

    private void ApplyCategoryFilter()
    {
        FilteredApps.Clear();
        var items = string.Equals(SelectedCategory, "All", StringComparison.OrdinalIgnoreCase)
            ? _allCatalogItems
            : _allCatalogItems.Where(a => string.Equals(a.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase));

        foreach (var item in items)
        {
            FilteredApps.Add(item);
        }
    }

    public IReadOnlyList<string> GetSelectedAppIds() =>
        _allCatalogItems.Where(a => a.IsSelected).Select(a => a.Id)
            .Concat(SearchResults.Where(r => r.IsSelected).Select(r => r.Id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [RelayCommand]
    public async Task InitializeAsync()
    {
        var status = await _winget.CheckStatusAsync();
        IsWingetAvailable = status.IsAvailable;
        WingetVersionText = status.IsAvailable
            ? $"Winget {status.Version}"
            : (status.Message ?? "Winget unavailable");
    }

    [RelayCommand]
    private async Task RepairWingetAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ProgressStatus = "Repairing Winget (App Installer)...";
        try
        {
            var ok = await _winget.RepairOrBootstrapAsync(line => _log.Info("WingetRepair", line));
            await InitializeAsync();
            ProgressStatus = ok ? "Winget repaired successfully." : "Winget repair failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void SelectPreset(string? presetName)
    {
        if (string.IsNullOrWhiteSpace(presetName))
        {
            return;
        }

        var presetIds = _catalog.GetPresetAppIds(presetName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var app in _allCatalogItems)
        {
            app.IsSelected = presetIds.Contains(app.Id);
        }

        OnPropertyChanged(nameof(SelectedCount));
        ProgressStatus = $"Preset '{presetName}' selected ({presetIds.Count} apps).";
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var app in _allCatalogItems)
        {
            app.IsSelected = false;
        }

        foreach (var row in SearchResults)
        {
            row.IsSelected = false;
        }

        OnPropertyChanged(nameof(SelectedCount));
    }

    [RelayCommand]
    private async Task SearchWingetAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchQuery) || IsBusy)
        {
            return;
        }

        IsBusy = true;
        ProgressStatus = $"Searching Winget for '{SearchQuery}'...";
        try
        {
            var rows = await _winget.SearchAsync(SearchQuery.Trim());
            SearchResults.Clear();
            foreach (var row in rows)
            {
                var vm = new SelectableWingetRow(row);
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(SelectableWingetRow.IsSelected))
                    {
                        OnPropertyChanged(nameof(SelectedCount));
                    }
                };
                SearchResults.Add(vm);
            }

            HasSearchResults = SearchResults.Count > 0;
            ProgressStatus = $"Found {SearchResults.Count} package(s) for '{SearchQuery}'.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallSelectedAsync()
    {
        var ids = GetSelectedAppIds();
        if (ids.Count == 0 || IsBusy)
        {
            return;
        }

        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        IsBusy = true;
        ProgressPercent = 0;

        var progress = new Progress<BatchProgress>(p =>
        {
            ProgressPercent = p.Total > 0 ? (double)p.Completed / p.Total * 100.0 : 0;
            ProgressStatus = $"{p.Status}: {p.CurrentItem} ({p.Completed}/{p.Total})";
        });

        try
        {
            var result = await _winget.InstallBatchAsync(
                ids,
                progress,
                line => _log.Info("Winget", line),
                _operationCts.Token);

            ProgressStatus = $"Done: {result.Succeeded} installed, {result.Failed} failed.";
            ProgressPercent = 100;
        }
        catch (OperationCanceledException)
        {
            ProgressStatus = "Installation cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CheckUpgradesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ProgressStatus = "Checking Winget upgrades...";
        try
        {
            var rows = await _winget.GetUpgradesAsync();
            UpgradeRows.Clear();
            foreach (var row in rows)
            {
                UpgradeRows.Add(new SelectableWingetRow(row) { IsSelected = true });
            }

            ProgressStatus = $"Found {UpgradeRows.Count} available upgrade(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UpgradeSelectedAsync()
    {
        var ids = UpgradeRows.Where(r => r.IsSelected).Select(r => r.Id).ToArray();
        if (ids.Length == 0 || IsBusy)
        {
            return;
        }

        _operationCts?.Dispose();
        _operationCts = new CancellationTokenSource();
        IsBusy = true;
        ProgressPercent = 0;

        var progress = new Progress<BatchProgress>(p =>
        {
            ProgressPercent = p.Total > 0 ? (double)p.Completed / p.Total * 100.0 : 0;
            ProgressStatus = $"{p.Status}: {p.CurrentItem} ({p.Completed}/{p.Total})";
        });

        try
        {
            var result = await _winget.UpgradeBatchAsync(
                ids,
                progress,
                line => _log.Info("Winget", line),
                _operationCts.Token);

            ProgressStatus = $"Upgrades complete: {result.Succeeded} updated, {result.Failed} failed.";
            ProgressPercent = 100;
        }
        catch (OperationCanceledException)
        {
            ProgressStatus = "Upgrade cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelOperation()
    {
        _operationCts?.Cancel();
    }
}
