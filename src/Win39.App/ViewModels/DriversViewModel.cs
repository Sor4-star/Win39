using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Win39.App.Resources;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Drivers;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class SelectableDriverUpdateVm : ObservableObject
{
    public SelectableDriverUpdateVm(DriverUpdateItem item)
    {
        Item = item;
    }

    public DriverUpdateItem Item { get; }
    public string UpdateId => Item.UpdateId;
    public string Title => Item.Title;
    public string Manufacturer => Item.DriverManufacturer ?? "Microsoft / OEM";
    public string Model => Item.DriverModel ?? string.Empty;
    public long MaxDownloadSizeBytes => Item.MaxDownloadSizeBytes;
    public bool RebootRequired => Item.RebootRequired;

    [ObservableProperty]
    private bool _isSelected = true;
}

public sealed class GpuRecommendationVm : ObservableObject
{
    private readonly LocalizationManager _localization;

    public GpuRecommendationVm(GpuRecommendation recommendation, LocalizationManager localization)
    {
        Recommendation = recommendation;
        _localization = localization;
    }

    public GpuRecommendation Recommendation { get; }
    public string Vendor => Recommendation.Vendor;
    public string DetectedAdapter => Recommendation.DetectedAdapter;
    public string? WingetId => Recommendation.WingetId;
    public bool HasWingetTool => !string.IsNullOrWhiteSpace(Recommendation.WingetId);
    public string OfficialUrl => Recommendation.OfficialUrl;

    public string Title =>
        _localization.CurrentLanguage.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? Recommendation.TitleEn
            : Recommendation.TitlePt;

    public void NotifyLanguageChanged() => OnPropertyChanged(nameof(Title));
}

public sealed partial class DriversViewModel : ObservableObject
{
    private readonly DeviceInventoryService _deviceInventory;
    private readonly WindowsUpdateDriverService _wuDriverService;
    private readonly GpuAdvisorService _gpuAdvisor;
    private readonly DriverBackupService _driverBackup;
    private readonly WingetService _winget;
    private readonly AppPaths _appPaths;
    private readonly LocalizationManager _localization;
    private readonly ILogService _log;

    public DriversViewModel(
        DeviceInventoryService deviceInventory,
        WindowsUpdateDriverService wuDriverService,
        GpuAdvisorService gpuAdvisor,
        DriverBackupService driverBackup,
        WingetService winget,
        AppPaths appPaths,
        LocalizationManager localization,
        ILogService log)
    {
        _deviceInventory = deviceInventory;
        _wuDriverService = wuDriverService;
        _gpuAdvisor = gpuAdvisor;
        _driverBackup = driverBackup;
        _winget = winget;
        _appPaths = appPaths;
        _localization = localization;
        _log = log;

        _localization.LanguageChanged += _ =>
        {
            foreach (var rec in GpuRecommendations)
            {
                rec.NotifyLanguageChanged();
            }
        };
    }

    public ObservableCollection<DriverDevice> Devices { get; } = [];
    public ObservableCollection<SelectableDriverUpdateVm> DriverUpdates { get; } = [];
    public ObservableCollection<GpuRecommendationVm> GpuRecommendations { get; } = [];

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private int _errorDeviceCount;

    [RelayCommand]
    public async Task ScanDevicesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Scanning PnP devices via WMI...";
        try
        {
            var devices = await _deviceInventory.ScanDevicesAsync();
            Devices.Clear();
            foreach (var dev in devices)
            {
                Devices.Add(dev);
            }

            ErrorDeviceCount = devices.Count(d => d.HasError);

            var displayAdapters = devices
                .Where(d => string.Equals(d.DeviceClass, "Display", StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Name)
                .ToArray();

            var platformDevices = devices
                .Where(d =>
                    string.Equals(d.DeviceClass, "Processor", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(d.DeviceClass, "System", StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Name)
                .ToArray();

            var motherboardVendor = devices
                .Where(d => string.Equals(d.DeviceClass, "System", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(d.Manufacturer) &&
                            !d.Manufacturer.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) &&
                            !d.Manufacturer.Contains("Standard", StringComparison.OrdinalIgnoreCase))
                .Select(d => d.Manufacturer)
                .FirstOrDefault();

            var recs = _gpuAdvisor.AnalyzeAdapters(displayAdapters)
                .Concat(_gpuAdvisor.AnalyzeChipsetAndPlatform(platformDevices, motherboardVendor))
                .ToList();
            GpuRecommendations.Clear();
            foreach (var rec in recs)
            {
                GpuRecommendations.Add(new GpuRecommendationVm(rec, _localization));
            }

            StatusMessage = $"Scanned {Devices.Count} devices ({ErrorDeviceCount} with errors).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SearchDriverUpdatesAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Searching Windows Update for driver updates...";
        try
        {
            var updates = await _wuDriverService.SearchDriverUpdatesAsync();
            DriverUpdates.Clear();
            foreach (var u in updates)
            {
                DriverUpdates.Add(new SelectableDriverUpdateVm(u));
            }

            StatusMessage = DriverUpdates.Count == 0
                ? "No pending driver updates found on Windows Update."
                : $"Found {DriverUpdates.Count} driver update(s).";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallSelectedUpdatesAsync()
    {
        var ids = DriverUpdates.Where(u => u.IsSelected).Select(u => u.UpdateId).ToArray();
        if (ids.Length == 0 || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Installing {ids.Length} driver update(s)...";
        try
        {
            var result = await _wuDriverService.InstallUpdatesAsync(ids, line => _log.Info("DriverWU", line));
            StatusMessage = result.Messages.LastOrDefault() ?? "Driver update operation finished.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallGpuToolAsync(GpuRecommendationVm? rec)
    {
        if (rec is null || !rec.HasWingetTool || IsBusy)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Installing {rec.WingetId} via Winget...";
        try
        {
            var result = await _gpuAdvisor.InstallRecommendedToolAsync(
                rec.Recommendation,
                _winget,
                line => _log.Info("GpuAdvisor", line));

            StatusMessage = result.Succeeded > 0
                ? $"Installed {rec.WingetId} successfully."
                : $"Failed to install {rec.WingetId}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenOfficialUrl(string? url)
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
            _log.Warn(nameof(DriversViewModel), $"Unable to open URL '{url}': {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task ExportDriversAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Select destination folder for pnputil driver export",
            InitialDirectory = _appPaths.BackupsDirectory
        };

        if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            return;
        }

        var targetFolder = dialog.FolderName;

        IsBusy = true;
        StatusMessage = $"Exporting third-party drivers to {targetFolder}...";
        try
        {
            var res = await _driverBackup.ExportDriversAsync(targetFolder, line => _log.Info("DriverBackup", line));
            StatusMessage = res.ExitCode == 0
                ? $"Drivers exported successfully to {targetFolder}."
                : $"Driver export finished with exit code {res.ExitCode}.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreDriversAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Select driver backup folder containing .inf files",
            InitialDirectory = _appPaths.BackupsDirectory
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = $"Restoring drivers from {dialog.FolderName}...";
        try
        {
            var res = await _driverBackup.RestoreDriversAsync(dialog.FolderName, line => _log.Info("DriverRestore", line));
            StatusMessage = res.ExitCode == 0
                ? "Drivers restored successfully via pnputil."
                : $"Driver restore finished with exit code {res.ExitCode}.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
