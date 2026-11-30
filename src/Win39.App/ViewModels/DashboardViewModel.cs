using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Win39.Core.Models;
using Win39.Core.Services.Monitoring;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly HardwareMonitorService _monitorService;
    private readonly RestorePointService _restorePointService;
    private readonly ExplorerService _explorerService;
    private readonly AppPaths _appPaths;
    private readonly ILogService _log;

    public DashboardViewModel(
        HardwareMonitorService monitorService,
        RestorePointService restorePointService,
        ExplorerService explorerService,
        AppPaths appPaths,
        ILogService log)
    {
        _monitorService = monitorService;
        _restorePointService = restorePointService;
        _explorerService = explorerService;
        _appPaths = appPaths;
        _log = log;

        IsPortableMode = _appPaths.IsPortable;
        DataRootPath = _appPaths.DataRoot;
    }

    public event Action? OpenWizardRequested;
    public event Action<string>? NavigateRequested;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _cpuSummary = "—";

    [ObservableProperty]
    private string _gpuSummary = "—";

    [ObservableProperty]
    private string _ramSummary = "—";

    [ObservableProperty]
    private string _osSummary = "Windows 11";

    [ObservableProperty]
    private string _motherboardSummary = "—";

    [ObservableProperty]
    private double _cpuUsagePercent;

    [ObservableProperty]
    private double _ramUsagePercent;

    [ObservableProperty]
    private string _ramUsageLabel = "—";

    [ObservableProperty]
    private string _networkLabel = "—";

    [ObservableProperty]
    private string _sensorModeLabel = "Native User-Mode";

    [ObservableProperty]
    private bool _isPortableMode;

    [ObservableProperty]
    private string _dataRootPath = string.Empty;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var invTask = _monitorService.GetInventoryAsync();
            var snapTask = _monitorService.SampleAsync();
            await Task.WhenAll(invTask, snapTask);

            var inv = invTask.Result;
            var snap = snapTask.Result;

            CpuSummary = inv.Cpu;
            GpuSummary = inv.Gpu;
            RamSummary = inv.RamSummary;
            OsSummary = inv.OsBuild;
            MotherboardSummary = inv.Motherboard;

            CpuUsagePercent = Math.Round(snap.CpuUsagePercent, 1);
            RamUsagePercent = snap.RamTotalGb > 0
                ? Math.Round((snap.RamUsedGb / snap.RamTotalGb) * 100.0, 1)
                : 0;
            RamUsageLabel = $"{snap.RamUsedGb:F1} / {snap.RamTotalGb:F1} GB";
            NetworkLabel = $"↓ {snap.NetworkDownMbps:F1} Mbps  ↑ {snap.NetworkUpMbps:F1} Mbps";
            SensorModeLabel = snap.ModeLabel;
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(DashboardViewModel), $"Failed to refresh dashboard metrics: {ex.Message}");
            StatusMessage = ex.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task CreateRestorePointAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        StatusMessage = "Creating Windows System Restore Point...";
        try
        {
            var ok = await _restorePointService.CreateRestorePointAsync("Win39 Manual Restore Point");
            StatusMessage = ok
                ? "System Restore Point created successfully."
                : "System Restore Point could not be created (check System Protection settings).";
        }
        finally
        {
            IsLoading = false;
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
            StatusMessage = $"Error restarting Explorer: {ex.Message}";
        }
    }

    [RelayCommand]
    private void LaunchWizard() => OpenWizardRequested?.Invoke();

    [RelayCommand]
    private void OpenProfiles() => NavigateRequested?.Invoke("Settings");
}
