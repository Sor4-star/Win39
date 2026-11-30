using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.App.Resources;
using Win39.Core.Models;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class NativePersonalizationItemVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public NativePersonalizationItemVm(PersonalizationItem item, LocalizationManager localization)
    {
        Item = item;
        _localization = localization;
    }

    public PersonalizationItem Item { get; }
    public string Id => Item.Id;
    public string Category => Item.Category;
    public bool RequiresExplorerRestart => Item.RequiresExplorerRestart;

    public string Name =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.NameEn
            : Item.NamePt;

    public string Description =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.DescriptionEn
            : Item.DescriptionPt;

    [ObservableProperty]
    private bool _isEnabled;

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
    }
}

public sealed partial class ThirdPartyModVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public ThirdPartyModVm(ThirdPartyModItem item, LocalizationManager localization)
    {
        Item = item;
        _localization = localization;
    }

    public ThirdPartyModItem Item { get; }
    public string Id => Item.Id;
    public string Name => Item.Name;
    public string WingetId => Item.WingetId;
    public string GitHubUrl => Item.GitHubUrl;

    public string Description =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.DescriptionEn
            : Item.DescriptionPt;

    public string CompatibilityWarning =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Item.CompatibilityWarningEn
            : Item.CompatibilityWarningPt;

    [ObservableProperty]
    private bool _isInstalled;

    public void NotifyLanguageChanged()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(CompatibilityWarning));
    }
}

public sealed partial class PersonalizationViewModel : ObservableObject
{
    private readonly NativePersonalizationService _nativeService;
    private readonly ThirdPartyModService _modService;
    private readonly ExplorerService _explorerService;
    private readonly SettingsService _settingsService;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    public PersonalizationViewModel(
        NativePersonalizationService nativeService,
        ThirdPartyModService modService,
        YasbViewModel yasb,
        AestheticsViewModel aesthetics,
        MediaAndWindowViewModel mediaAndWindow,
        WallpaperStudioViewModel wallpaperStudio,
        ExplorerService explorerService,
        SettingsService settingsService,
        LocalizationManager localization,
        ILogService log)
    {
        _nativeService = nativeService;
        _modService = modService;
        Yasb = yasb;
        Aesthetics = aesthetics;
        MediaAndWindow = mediaAndWindow;
        WallpaperStudio = wallpaperStudio;
        _explorerService = explorerService;
        _settingsService = settingsService;
        _localization = localization;
        _log = log;

        foreach (var item in _nativeService.GetItems())
        {
            NativeItems.Add(new NativePersonalizationItemVm(item, _localization));
        }

        foreach (var mod in _modService.GetCuratedMods())
        {
            ThirdPartyMods.Add(new ThirdPartyModVm(mod, _localization));
        }

        _localization.LanguageChanged += _ =>
        {
            foreach (var item in NativeItems)
            {
                item.NotifyLanguageChanged();
            }

            foreach (var mod in ThirdPartyMods)
            {
                mod.NotifyLanguageChanged();
            }
        };
    }

    public YasbViewModel Yasb { get; }
    public AestheticsViewModel Aesthetics { get; }
    public MediaAndWindowViewModel MediaAndWindow { get; }
    public WallpaperStudioViewModel WallpaperStudio { get; }
    public ObservableCollection<NativePersonalizationItemVm> NativeItems { get; } = [];
    public ObservableCollection<ThirdPartyModVm> ThirdPartyMods { get; } = [];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var nativeStates = await _nativeService.DetectStatesAsync();
            foreach (var item in NativeItems)
            {
                item.IsEnabled = nativeStates.TryGetValue(item.Id, out var enabled) && enabled;
            }

            var modStates = await _modService.DetectInstalledAsync();
            foreach (var mod in ThirdPartyMods)
            {
                mod.IsInstalled = modStates.TryGetValue(mod.Id, out var installed) && installed;
            }

            StatusMessage = _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                ? "Personalization states refreshed."
                : "Estados de personalização atualizados.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ToggleNativeItemAsync(NativePersonalizationItemVm? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var autoRestart = _settingsService.Load().AutoRestartExplorer && item.RequiresExplorerRestart;
            await _nativeService.ApplyAsync(item.Id, item.IsEnabled, restartExplorer: autoRestart);
            StatusMessage = $"Updated '{item.Name}' = {(item.IsEnabled ? "ON" : "OFF")}.";
        }
        catch (Exception ex)
        {
            _log.Error(nameof(PersonalizationViewModel), $"Failed to apply '{item.Id}'.", ex);
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestartExplorerAsync()
    {
        try
        {
            await _explorerService.RestartExplorerAsync();
            StatusMessage = "Windows Explorer restarted.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    [RelayCommand]
    private async Task InstallModAsync(ThirdPartyModVm? mod)
    {
        if (mod is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Installing {mod.Name} ({mod.WingetId}) via Winget...";
        try
        {
            var ok = await _modService.InstallAsync(mod.Id, line =>
            {
                _log.Info("Mods", line);
                if (!string.IsNullOrWhiteSpace(line) && line.Length > 3)
                {
                    StatusMessage = $"{mod.Name}: {line.Trim()}";
                }
            });
            if (ok)
            {
                mod.IsInstalled = true;
                StatusMessage = $"Installed {mod.Name} successfully!";
            }
            else
            {
                StatusMessage = $"Failed to install {mod.Name}. Check the Log Console for details.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UninstallModAsync(ThirdPartyModVm? mod)
    {
        if (mod is null || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Uninstalling {mod.Name} via Winget...";
        try
        {
            var ok = await _modService.UninstallAsync(mod.Id, line => _log.Info("Mods", line));
            if (ok)
            {
                mod.IsInstalled = false;
                StatusMessage = $"Uninstalled {mod.Name}.";
            }
            else
            {
                StatusMessage = $"Failed to uninstall {mod.Name}.";
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenGitHub(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(PersonalizationViewModel), $"Unable to open URL '{url}': {ex.Message}");
        }
    }
}
