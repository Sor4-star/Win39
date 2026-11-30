using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Win39.App.Resources;
using Win39.App.Skins;
using Win39.Core.Models;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.Profiles;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.App.ViewModels;

public sealed partial class SettingsProfilesViewModel : ObservableObject
{
    private readonly AppPaths _appPaths;
    private readonly SettingsService _settingsService;
    private readonly SkinLoaderService _skinLoader;
    private readonly SkinManager _skinManager;
    private readonly LocalizationManager _localization;
    private readonly ProfileService _profileService;
    private readonly TweakEngineService _tweakEngine;
    private readonly NativePersonalizationService _personalizationService;
    private readonly ILogService _log;

    private bool _suppressSave;

    public SettingsProfilesViewModel(
        AppPaths appPaths,
        SettingsService settingsService,
        SkinLoaderService skinLoader,
        SkinManager skinManager,
        LocalizationManager localization,
        ProfileService profileService,
        TweakEngineService tweakEngine,
        NativePersonalizationService personalizationService,
        ILogService log)
    {
        _appPaths = appPaths;
        _settingsService = settingsService;
        _skinLoader = skinLoader;
        _skinManager = skinManager;
        _localization = localization;
        _profileService = profileService;
        _tweakEngine = tweakEngine;
        _personalizationService = personalizationService;
        _log = log;

        IsPortableMode = _appPaths.IsPortable;
        DataRootPath = _appPaths.DataRoot;

        LoadSettings();
        RefreshSkins();
    }

    public ObservableCollection<SkinDefinition> Skins { get; } = [];
    public ObservableCollection<string> ImportWarnings { get; } = [];

    public event Action<bool>? ShowLogConsoleChanged;
    public event Action? SkinsRefreshed;

    public void SyncShowLogConsole(bool value)
    {
        if (ShowLogConsole == value)
        {
            return;
        }

        _suppressSave = true;
        ShowLogConsole = value;
        _suppressSave = false;
    }

    [ObservableProperty]
    private bool _isPortableMode;

    [ObservableProperty]
    private string _dataRootPath = string.Empty;

    [ObservableProperty]
    private bool _autoCreateRestorePoint;

    [ObservableProperty]
    private bool _autoRestartExplorer;

    [ObservableProperty]
    private bool _showLogConsole;

    [ObservableProperty]
    private string _profileName = "My Win39 Setup";

    [ObservableProperty]
    private ProfileData? _importedProfile;

    [ObservableProperty]
    private string _importedProfileSummary = string.Empty;

    [ObservableProperty]
    private bool _hasImportedProfile;

    [ObservableProperty]
    private bool _hasImportWarnings;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    private void LoadSettings()
    {
        _suppressSave = true;
        var s = _settingsService.Load();
        AutoCreateRestorePoint = s.AutoCreateRestorePoint;
        AutoRestartExplorer = s.AutoRestartExplorer;
        ShowLogConsole = s.ShowLogConsole;
        _suppressSave = false;
    }

    private void SaveBehaviorSettings()
    {
        if (_suppressSave)
        {
            return;
        }

        var s = _settingsService.Load();
        s.AutoCreateRestorePoint = AutoCreateRestorePoint;
        s.AutoRestartExplorer = AutoRestartExplorer;
        s.ShowLogConsole = ShowLogConsole;
        _settingsService.Save(s);
    }

    partial void OnAutoCreateRestorePointChanged(bool value) => SaveBehaviorSettings();
    partial void OnAutoRestartExplorerChanged(bool value) => SaveBehaviorSettings();
    partial void OnShowLogConsoleChanged(bool value)
    {
        SaveBehaviorSettings();
        if (!_suppressSave)
        {
            ShowLogConsoleChanged?.Invoke(value);
        }
    }

    [RelayCommand]
    public void RefreshSkins()
    {
        Skins.Clear();
        foreach (var skin in _skinLoader.LoadAllSkins())
        {
            Skins.Add(skin);
        }

        SkinsRefreshed?.Invoke();
    }

    [RelayCommand]
    private void ApplySkin(SkinDefinition? skin)
    {
        if (skin is null)
        {
            return;
        }

        _skinManager.ApplySkin(skin);
        var s = _settingsService.Load();
        s.SkinId = skin.Id;
        _settingsService.Save(s);
        StatusMessage = $"Applied skin '{skin.DisplayName}'.";
    }

    [RelayCommand]
    private void SetLanguage(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return;
        }

        _localization.ApplyLanguage(culture);
        var s = _settingsService.Load();
        s.Language = _localization.CurrentLanguage;
        _settingsService.Save(s);
        StatusMessage = $"Language set to {_localization.CurrentLanguage}.";
    }

    [RelayCommand]
    private void OpenSkinsFolder()
    {
        _appPaths.EnsureDirectoriesExist();
        OpenFolder(_appPaths.SkinsDirectory);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        _appPaths.EnsureDirectoriesExist();
        OpenFolder(_appPaths.LogsDirectory);
    }

    [RelayCommand]
    private async Task ExportProfileAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _appPaths.EnsureDirectoriesExist();
        var dialog = new SaveFileDialog
        {
            Title = "Export Win39 Profile",
            Filter = "Win39 Profile (*.json)|*.json",
            InitialDirectory = _appPaths.ProfilesDirectory,
            FileName = $"{SanitizeFileName(ProfileName)}.json"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Detecting current state and exporting profile...";
        try
        {
            var tweakStates = await _tweakEngine.DetectStatesAsync();
            var activeTweaks = tweakStates.Where(kv => kv.Value).Select(kv => kv.Key).ToList();
            var persStates = await _personalizationService.DetectStatesAsync();

            var profile = new ProfileData(
                SchemaVersion: ProfileService.DefaultSchemaVersion,
                Name: string.IsNullOrWhiteSpace(ProfileName) ? "Win39 Profile" : ProfileName.Trim(),
                CreatedUtc: DateTime.UtcNow,
                SkinId: _skinManager.CurrentSkin?.Id ?? "classic-miku",
                Language: _localization.CurrentLanguage,
                AppIds: [],
                TweakIds: activeTweaks,
                PersonalizationStates: new Dictionary<string, bool>(persStates, StringComparer.OrdinalIgnoreCase));

            await _profileService.ExportAsync(dialog.FileName, profile);
            StatusMessage = $"Exported profile to {Path.GetFileName(dialog.FileName)}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ImportProfileAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _appPaths.EnsureDirectoriesExist();
        var dialog = new OpenFileDialog
        {
            Title = "Import Win39 Profile",
            Filter = "Win39 Profile (*.json)|*.json",
            InitialDirectory = _appPaths.ProfilesDirectory
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _profileService.ImportAsync(dialog.FileName);
            ImportWarnings.Clear();
            foreach (var warning in result.Warnings)
            {
                ImportWarnings.Add(warning);
            }

            HasImportWarnings = ImportWarnings.Count > 0;

            if (!result.Success || result.Profile is null)
            {
                ImportedProfile = null;
                HasImportedProfile = false;
                ImportedProfileSummary = string.Empty;
                StatusMessage = result.ErrorMessage ?? "Failed to import profile.";
                return;
            }

            ImportedProfile = result.Profile;
            HasImportedProfile = true;
            ImportedProfileSummary =
                $"{result.Profile.Name} — {result.Profile.AppIds.Count} app(s), " +
                $"{result.Profile.TweakIds.Count} tweak(s), " +
                $"{result.Profile.PersonalizationStates.Count} personalization item(s)";
            StatusMessage = $"Imported profile '{result.Profile.Name}'. Ready to apply.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplyImportedProfileAsync()
    {
        if (ImportedProfile is null || IsBusy)
        {
            return;
        }

        var outOfCatalog = _profileService.GetOutOfCatalogAppIds(ImportedProfile);
        if (outOfCatalog.Count > 0)
        {
            var listing = string.Join("\n• ", outOfCatalog);
            var confirm = System.Windows.MessageBox.Show(
                "Este perfil contém pacotes Winget fora do catálogo curado do Win39 que serão instalados silenciosamente como administrador:\n\n" +
                $"• {listing}\n\nDeseja continuar com a instalação?",
                "Win39 — Confirmar pacotes fora do catálogo",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning);

            if (confirm != System.Windows.MessageBoxResult.Yes)
            {
                StatusMessage = "Aplicação do perfil cancelada.";
                return;
            }
        }

        IsBusy = true;
        StatusMessage = $"Applying profile '{ImportedProfile.Name}'...";
        try
        {
            var settingsUpdated = false;
            var settings = _settingsService.Load();

            if (!string.IsNullOrWhiteSpace(ImportedProfile.SkinId))
            {
                var skin = _skinLoader.GetByIdOrDefault(ImportedProfile.SkinId);
                _skinManager.ApplySkin(skin);
                settings.SkinId = skin.Id;
                settingsUpdated = true;
            }

            if (!string.IsNullOrWhiteSpace(ImportedProfile.Language))
            {
                _localization.ApplyLanguage(ImportedProfile.Language);
                settings.Language = _localization.CurrentLanguage;
                settingsUpdated = true;
            }

            if (settingsUpdated)
            {
                _settingsService.Save(settings);
            }

            var result = await _profileService.ApplyProfileAsync(
                ImportedProfile,
                createRestorePoint: AutoCreateRestorePoint,
                onLog: line => _log.Info("Profile", line));

            StatusMessage = $"Profile applied: {result.Succeeded} succeeded, {result.Failed} failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(SettingsProfilesViewModel), $"Failed to open folder '{path}': {ex.Message}");
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((name ?? "win39-profile").Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "win39-profile" : cleaned;
    }
}
