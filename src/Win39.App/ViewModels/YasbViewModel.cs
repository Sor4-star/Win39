using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.Core.Models;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed class YasbThemeCardVm
{
    public YasbThemeCardVm(YasbThemeItem item)
    {
        Item = item;
        WidgetSummary = item.Widgets.Count > 0
            ? string.Join(" · ", item.Widgets.Take(6)) + (item.Widgets.Count > 6 ? $" +{item.Widgets.Count - 6}" : string.Empty)
            : string.Empty;
    }

    public YasbThemeItem Item { get; }
    public string Name => Item.Name;
    public string Author => Item.Author;
    public string Description => Item.Description;
    public string ImageUrl => Item.ImageUrl;
    public bool HasImage => !string.IsNullOrWhiteSpace(Item.ImageUrl);
    public string WidgetSummary { get; }
}

public sealed partial class YasbViewModel : ObservableObject
{
    private readonly YasbService _yasbService;
    private readonly ILogService _log;
    private readonly List<YasbThemeCardVm> _allThemes = [];

    public YasbViewModel(YasbService yasbService, ILogService log)
    {
        _yasbService = yasbService;
        _log = log;
        RefreshStatus();
    }

    public ObservableCollection<YasbThemeCardVm> FilteredThemes { get; } = [];

    [ObservableProperty]
    private bool _isInstalled;

    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _hasBackup;

    [ObservableProperty]
    private string _configDirectory = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private int _totalThemesCount;

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public void RefreshStatus()
    {
        var status = _yasbService.GetStatus();
        IsInstalled = status.IsInstalled;
        IsRunning = status.IsRunning;
        HasBackup = status.HasWin39Backup;
        ConfigDirectory = status.ConfigDirectory;
    }

    [RelayCommand]
    public async Task LoadThemesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Loading YASB community themes from GitHub...";
        try
        {
            RefreshStatus();
            var themes = await _yasbService.FetchThemesAsync();
            _allThemes.Clear();
            foreach (var t in themes)
            {
                _allThemes.Add(new YasbThemeCardVm(t));
            }

            TotalThemesCount = _allThemes.Count;
            ApplyFilter();
            StatusMessage = $"Loaded {_allThemes.Count} YASB themes.";
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(YasbViewModel), $"Failed to fetch YASB themes: {ex.Message}");
            StatusMessage = $"Error loading themes: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallYasbAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Installing YASB (AmN.yasb) via Winget...";
        try
        {
            var ok = await _yasbService.InstallYasbAsync(line => _log.Info("YASB", line));
            RefreshStatus();
            StatusMessage = ok
                ? "YASB installed successfully!"
                : "YASB installation failed. Check the log console.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UninstallYasbAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        StatusMessage = "Uninstalling YASB...";
        try
        {
            var ok = await _yasbService.UninstallYasbAsync(line => _log.Info("YASB", line));
            RefreshStatus();
            StatusMessage = ok ? "YASB uninstalled." : "Failed to uninstall YASB.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestartYasbAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var ok = await _yasbService.RestartYasbAsync();
            RefreshStatus();
            StatusMessage = ok ? "YASB restarted." : "YASB executable not found — install YASB first.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyThemeAsync(YasbThemeCardVm? card)
    {
        if (card is null || IsBusy) return;

        var confirm = System.Windows.MessageBox.Show(
            $"O tema '{card.Name}' (por {card.Author}) será baixado de amnweb/yasb-themes e substituirá seu config.yaml e styles.css.\n\n" +
            "Configs do YASB podem definir widgets que executam comandos locais. Deseja aplicar este tema?",
            "Win39 — Confirmar tema do YASB",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (confirm != System.Windows.MessageBoxResult.Yes)
        {
            StatusMessage = "Aplicação do tema YASB cancelada.";
            return;
        }

        IsBusy = true;
        StatusMessage = $"Downloading & applying '{card.Name}'...";
        try
        {
            await _yasbService.ApplyThemeAsync(card.Item, restartYasb: IsInstalled);
            RefreshStatus();
            StatusMessage = $"Applied YASB theme '{card.Name}'! (Original config backed up in backup-win39)";
        }
        catch (Exception ex)
        {
            _log.Error(nameof(YasbViewModel), $"Failed to apply YASB theme '{card.Name}'.", ex);
            StatusMessage = $"Error applying theme: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreBackupAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var ok = await _yasbService.RestoreBackupAsync(restartYasb: IsInstalled);
            RefreshStatus();
            StatusMessage = ok ? "Restored original YASB config from Win39 backup." : "No YASB backup found.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenConfigYaml() => OpenPath(_yasbService.ConfigYamlPath, ensureDir: true);

    [RelayCommand]
    private void OpenStylesCss() => OpenPath(_yasbService.StylesCssPath, ensureDir: true);

    [RelayCommand]
    private void OpenConfigFolder() => OpenPath(_yasbService.ConfigDirectory, ensureDir: true);

    [RelayCommand]
    private void OpenYasbGitHub() => OpenPath(YasbService.YasbGitHubUrl, ensureDir: false);

    private void OpenPath(string target, bool ensureDir)
    {
        try
        {
            if (ensureDir)
            {
                Directory.CreateDirectory(_yasbService.ConfigDirectory);
                if (target.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) ||
                    target.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
                {
                    if (!File.Exists(target))
                    {
                        File.WriteAllText(target, string.Empty);
                    }
                }
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(YasbViewModel), $"Unable to open '{target}': {ex.Message}");
            StatusMessage = ex.Message;
        }
    }

    private void ApplyFilter()
    {
        FilteredThemes.Clear();
        var q = SearchQuery?.Trim() ?? string.Empty;

        foreach (var theme in _allThemes)
        {
            if (q.Length > 0 &&
                !theme.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !theme.Author.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !theme.Description.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !theme.WidgetSummary.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            FilteredThemes.Add(theme);
        }
    }
}
