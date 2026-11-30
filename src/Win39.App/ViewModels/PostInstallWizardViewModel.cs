using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Profiles;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.App.ViewModels;

public sealed partial class PostInstallWizardViewModel : ObservableObject
{
    private readonly AppCatalogService _appCatalog;
    private readonly TweakCatalogService _tweakCatalog;
    private readonly ProfileService _profileService;
    private readonly RestorePointService _restorePointService;
    private readonly ExplorerService _explorerService;
    private readonly ILogService _log;

    private CancellationTokenSource? _applyCts;

    public PostInstallWizardViewModel(
        AppCatalogService appCatalog,
        TweakCatalogService tweakCatalog,
        ProfileService profileService,
        RestorePointService restorePointService,
        ExplorerService explorerService,
        ILogService log)
    {
        _appCatalog = appCatalog;
        _tweakCatalog = tweakCatalog;
        _profileService = profileService;
        _restorePointService = restorePointService;
        _explorerService = explorerService;
        _log = log;
    }

    public ObservableCollection<string> ExecutionLogs { get; } = [];

    [ObservableProperty]
    private int _currentStep = 1;

    // Step 1: Restore Point
    [ObservableProperty]
    private bool _createRestorePoint = true;

    // Step 2: App Preset
    [ObservableProperty]
    private string _selectedAppPreset = "Essential";

    // Step 3: Tweak Profile & Quick Personalization
    [ObservableProperty]
    private string _selectedTweakProfile = "Safe";

    [ObservableProperty]
    private bool _enableDarkMode = true;

    [ObservableProperty]
    private bool _enableClassicContextMenu;

    [ObservableProperty]
    private bool _showFileExtensions = true;

    [ObservableProperty]
    private bool _hideWidgets = true;

    // Step 4: Execution
    [ObservableProperty]
    private bool _isRunning;

    [ObservableProperty]
    private bool _isCompleted;

    [ObservableProperty]
    private double _progressPercent;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public bool IsStep1 => CurrentStep == 1;
    public bool IsStep2 => CurrentStep == 2;
    public bool IsStep3 => CurrentStep == 3;
    public bool IsStep4 => CurrentStep == 4;
    public bool CanGoBack => CurrentStep > 1 && !IsRunning;
    public bool CanGoNext => CurrentStep < 4 && !IsRunning;

    public string ReviewSummary
    {
        get
        {
            var appCount = string.Equals(SelectedAppPreset, "None", StringComparison.OrdinalIgnoreCase)
                ? 0
                : _appCatalog.GetPresetAppIds(SelectedAppPreset).Count;
            var tweakCount = string.Equals(SelectedTweakProfile, "None", StringComparison.OrdinalIgnoreCase)
                ? 0
                : _tweakCatalog.GetProfileTweakIds(SelectedTweakProfile).Count;
            var persCount = (EnableDarkMode ? 2 : 0) + (EnableClassicContextMenu ? 1 : 0) +
                            (ShowFileExtensions ? 1 : 0) + (HideWidgets ? 1 : 0);

            return $"Restore Point: {(CreateRestorePoint ? "Yes" : "Skip")}\n" +
                   $"App Preset: {SelectedAppPreset} ({appCount} app(s))\n" +
                   $"Tweak Profile: {SelectedTweakProfile} ({tweakCount} tweak(s))\n" +
                   $"Personalization Tweaks: {persCount} item(s)";
        }
    }

    partial void OnCurrentStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(IsStep4));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoNext));
        OnPropertyChanged(nameof(ReviewSummary));
    }

    partial void OnIsRunningChanged(bool value)
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoNext));
    }

    partial void OnCreateRestorePointChanged(bool value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnSelectedAppPresetChanged(string value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnSelectedTweakProfileChanged(string value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnEnableDarkModeChanged(bool value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnEnableClassicContextMenuChanged(bool value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnShowFileExtensionsChanged(bool value) => OnPropertyChanged(nameof(ReviewSummary));
    partial void OnHideWidgetsChanged(bool value) => OnPropertyChanged(nameof(ReviewSummary));

    [RelayCommand]
    private void NextStep()
    {
        if (CurrentStep < 4 && !IsRunning)
        {
            CurrentStep++;
        }
    }

    [RelayCommand]
    private void PreviousStep()
    {
        if (CurrentStep > 1 && !IsRunning)
        {
            CurrentStep--;
        }
    }

    [RelayCommand]
    private void SelectAppPreset(string? preset)
    {
        if (!string.IsNullOrWhiteSpace(preset))
        {
            SelectedAppPreset = preset;
        }
    }

    [RelayCommand]
    private void SelectTweakProfile(string? profile)
    {
        if (!string.IsNullOrWhiteSpace(profile))
        {
            SelectedTweakProfile = profile;
        }
    }

    [RelayCommand]
    private async Task ApplyWizardAsync()
    {
        if (IsRunning)
        {
            return;
        }

        _applyCts?.Dispose();
        _applyCts = new CancellationTokenSource();
        var ct = _applyCts.Token;

        IsRunning = true;
        IsCompleted = false;
        ProgressPercent = 0;
        ExecutionLogs.Clear();

        void AppendLog(string line)
        {
            _log.Info("Wizard", line);
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
            {
                ExecutionLogs.Add(line);
            }
            else
            {
                _ = dispatcher.InvokeAsync(() => ExecutionLogs.Add(line));
            }
        }

        try
        {
            if (CreateRestorePoint)
            {
                StatusMessage = "Creating Windows System Restore Point...";
                await _restorePointService.CreateRestorePointAsync("Win39 Post-Install Wizard", AppendLog, ct);
            }

            var appIds = string.Equals(SelectedAppPreset, "None", StringComparison.OrdinalIgnoreCase)
                ? new List<string>()
                : _appCatalog.GetPresetAppIds(SelectedAppPreset).ToList();

            var tweakIds = string.Equals(SelectedTweakProfile, "None", StringComparison.OrdinalIgnoreCase)
                ? new List<string>()
                : _tweakCatalog.GetProfileTweakIds(SelectedTweakProfile).ToList();

            var pers = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (EnableDarkMode)
            {
                pers["dark-mode-system"] = true;
                pers["dark-mode-apps"] = true;
            }
            if (EnableClassicContextMenu)
            {
                pers["classic-context-menu"] = true;
            }
            if (ShowFileExtensions)
            {
                pers["show-file-extensions"] = true;
            }
            if (HideWidgets)
            {
                pers["hide-widgets"] = true;
            }

            var profile = new ProfileData(
                SchemaVersion: ProfileService.DefaultSchemaVersion,
                Name: "Post-Install Wizard",
                CreatedUtc: DateTime.UtcNow,
                SkinId: null,
                Language: null,
                AppIds: appIds,
                TweakIds: tweakIds,
                PersonalizationStates: pers);

            var progress = new Progress<BatchProgress>(p =>
            {
                ProgressPercent = p.Total > 0 ? (double)p.Completed / p.Total * 100.0 : 100.0;
                StatusMessage = $"{p.Status}: {p.CurrentItem} ({p.Completed}/{p.Total})";
            });

            var result = await _profileService.ApplyProfileAsync(
                profile,
                createRestorePoint: false,
                progress: progress,
                onLog: AppendLog,
                ct: ct);

            if (EnableClassicContextMenu || ShowFileExtensions)
            {
                AppendLog("Restarting Windows Explorer to apply shell changes...");
                await _explorerService.RestartExplorerAsync(ct);
            }

            ProgressPercent = 100;
            IsCompleted = true;
            StatusMessage = $"Completed: {result.Succeeded} succeeded, {result.Failed} failed.";
            AppendLog(StatusMessage);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Wizard execution cancelled.";
            AppendLog(StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
            AppendLog(StatusMessage);
        }
        finally
        {
            IsRunning = false;
        }
    }

    [RelayCommand]
    private void CancelApply()
    {
        _applyCts?.Cancel();
    }
}
