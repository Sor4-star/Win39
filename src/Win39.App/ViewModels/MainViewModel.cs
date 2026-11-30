using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.App.Resources;
using Win39.App.Skins;
using Win39.Core.Models;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly SkinLoaderService _skinLoader;
    private readonly SkinManager _skinManager;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    private AppSettings _settings;
    private bool _suppressUpdates;

    public MainViewModel(
        SettingsService settingsService,
        SkinLoaderService skinLoader,
        SkinManager skinManager,
        LocalizationManager localization,
        UacContextService uacContextService,
        ILogService log,
        DashboardViewModel dashboard,
        AppStoreViewModel appStore,
        TweaksViewModel tweaks,
        PersonalizationViewModel personalization,
        MonitorViewModel monitor,
        DriversViewModel drivers,
        SettingsProfilesViewModel settingsProfiles)
    {
        _settingsService = settingsService;
        _skinLoader = skinLoader;
        _skinManager = skinManager;
        _localization = localization;
        _log = log;

        Dashboard = dashboard;
        AppStore = appStore;
        Tweaks = tweaks;
        Personalization = personalization;
        Monitor = monitor;
        Drivers = drivers;
        SettingsProfiles = settingsProfiles;

        _settings = _settingsService.Load();
        IsLogConsoleVisible = _settings.ShowLogConsole;

        var uacInfo = uacContextService.GetContextInfo();
        ShowUacWarningBanner = uacInfo.IsOverTheShoulderMismatch;
        UacContextSummary = uacInfo.IsOverTheShoulderMismatch
            ? $"{uacInfo.TokenUser} ≠ {uacInfo.InteractiveUser}"
            : uacInfo.TokenUser;

        RefreshSkins();

        _suppressUpdates = true;
        SelectedSkin = AvailableSkins.FirstOrDefault(s =>
            string.Equals(s.Id, _settings.SkinId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableSkins.FirstOrDefault();
        CurrentLanguage = _localization.CurrentLanguage;
        _suppressUpdates = false;

        _skinManager.SkinChanged += skin =>
        {
            _suppressUpdates = true;
            SelectedSkin = AvailableSkins.FirstOrDefault(s =>
                string.Equals(s.Id, skin.Id, StringComparison.OrdinalIgnoreCase));
            _suppressUpdates = false;
        };

        _localization.LanguageChanged += lang =>
        {
            _suppressUpdates = true;
            CurrentLanguage = lang;
            _suppressUpdates = false;
        };

        SettingsProfiles.ShowLogConsoleChanged += visible =>
        {
            _suppressUpdates = true;
            IsLogConsoleVisible = visible;
            _suppressUpdates = false;
        };

        SettingsProfiles.SkinsRefreshed += RefreshSkins;

        CurrentPageKey = "Dashboard";
        CurrentPageViewModel = Dashboard;
    }

    public DashboardViewModel Dashboard { get; }
    public AppStoreViewModel AppStore { get; }
    public TweaksViewModel Tweaks { get; }
    public PersonalizationViewModel Personalization { get; }
    public MonitorViewModel Monitor { get; }
    public DriversViewModel Drivers { get; }
    public SettingsProfilesViewModel SettingsProfiles { get; }

    public ObservableCollection<SkinDefinition> AvailableSkins { get; } = [];

    public event Action? OpenWizardRequested;

    [ObservableProperty]
    private string _currentPageKey = "Dashboard";

    [ObservableProperty]
    private object? _currentPageViewModel;

    [ObservableProperty]
    private SkinDefinition? _selectedSkin;

    [ObservableProperty]
    private string _currentLanguage = "pt-BR";

    [ObservableProperty]
    private bool _isLogConsoleVisible;

    [ObservableProperty]
    private bool _showUacWarningBanner;

    [ObservableProperty]
    private string _uacContextSummary = string.Empty;

    public string LanguageToggleLabel =>
        CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "EN-US" : "PT-BR";

    partial void OnSelectedSkinChanged(SkinDefinition? value)
    {
        if (_suppressUpdates || value is null)
        {
            return;
        }

        _skinManager.ApplySkin(value);
        _settings = _settingsService.Load();
        _settings.SkinId = value.Id;
        _settingsService.Save(_settings);
    }

    partial void OnCurrentLanguageChanged(string value)
    {
        OnPropertyChanged(nameof(LanguageToggleLabel));
    }

    partial void OnIsLogConsoleVisibleChanged(bool value)
    {
        if (_suppressUpdates)
        {
            return;
        }

        _settings = _settingsService.Load();
        _settings.ShowLogConsole = value;
        _settingsService.Save(_settings);
        SettingsProfiles.SyncShowLogConsole(value);
    }

    public void RefreshSkins()
    {
        var currentId = SelectedSkin?.Id ?? _skinManager.CurrentSkin?.Id ?? _settings.SkinId;
        AvailableSkins.Clear();
        foreach (var skin in _skinLoader.LoadAllSkins())
        {
            AvailableSkins.Add(skin);
        }

        _suppressUpdates = true;
        SelectedSkin = AvailableSkins.FirstOrDefault(s =>
            string.Equals(s.Id, currentId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableSkins.FirstOrDefault();
        _suppressUpdates = false;
    }

    [RelayCommand]
    public void Navigate(string? pageKey)
    {
        if (string.IsNullOrWhiteSpace(pageKey))
        {
            return;
        }

        if (string.Equals(CurrentPageKey, "Monitor", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(pageKey, "Monitor", StringComparison.OrdinalIgnoreCase))
        {
            Monitor.StopMonitoring();
        }

        CurrentPageKey = pageKey;
        CurrentPageViewModel = pageKey switch
        {
            "Dashboard" => Dashboard,
            "AppStore" => AppStore,
            "Tweaks" => Tweaks,
            "Personalization" => Personalization,
            "Monitor" => Monitor,
            "Drivers" => Drivers,
            "Settings" => SettingsProfiles,
            _ => Dashboard
        };

        if (string.Equals(pageKey, "Monitor", StringComparison.OrdinalIgnoreCase))
        {
            Monitor.StartMonitoring();
        }

        _log.Info(nameof(MainViewModel), $"Navigated to {pageKey}.");
    }

    [RelayCommand]
    private void ToggleLanguage()
    {
        var next = CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "pt-BR"
            : "en-US";

        _localization.ApplyLanguage(next);
        _settings = _settingsService.Load();
        _settings.Language = next;
        _settingsService.Save(_settings);
    }

    [RelayCommand]
    private void ToggleLogConsole()
    {
        IsLogConsoleVisible = !IsLogConsoleVisible;
    }

    [RelayCommand]
    private void DismissUacWarning()
    {
        ShowUacWarningBanner = false;
    }

    [RelayCommand]
    private void OpenWizard()
    {
        OpenWizardRequested?.Invoke();
    }
}
