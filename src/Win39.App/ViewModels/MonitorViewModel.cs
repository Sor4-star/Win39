using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Win39.Core.Models;
using Win39.Core.Services.Monitoring;
using Win39.Core.Services.System;

namespace Win39.App.ViewModels;

public sealed partial class MonitorViewModel : ObservableObject
{
    private const int HistoryCapacity = 60;

    private readonly HardwareMonitorService _monitorService;
    private readonly ILogService _log;

    private readonly ObservableCollection<double> _cpuHistory = [];
    private readonly ObservableCollection<double> _ramHistory = [];
    private readonly ObservableCollection<double> _netDownHistory = [];
    private readonly ObservableCollection<double> _netUpHistory = [];

    private CancellationTokenSource? _pollingCts;
    private bool _inventoryLoaded;

    public MonitorViewModel(HardwareMonitorService monitorService, ILogService log)
    {
        _monitorService = monitorService;
        _log = log;

        for (var i = 0; i < HistoryCapacity; i++)
        {
            _cpuHistory.Add(0);
            _ramHistory.Add(0);
            _netDownHistory.Add(0);
            _netUpHistory.Add(0);
        }

        CpuRamSeries =
        [
            new LineSeries<double>
            {
                Name = "CPU %",
                Values = _cpuHistory,
                Fill = new SolidColorPaint(new SKColor(57, 197, 187, 45)),
                Stroke = new SolidColorPaint(new SKColor(57, 197, 187, 255), 2.5f),
                GeometrySize = 0,
                LineSmoothness = 0.4
            },
            new LineSeries<double>
            {
                Name = "RAM %",
                Values = _ramHistory,
                Fill = new SolidColorPaint(new SKColor(225, 40, 133, 35)),
                Stroke = new SolidColorPaint(new SKColor(225, 40, 133, 255), 2.5f),
                GeometrySize = 0,
                LineSmoothness = 0.4
            }
        ];

        NetworkSeries =
        [
            new LineSeries<double>
            {
                Name = "Down (Mbps)",
                Values = _netDownHistory,
                Fill = new SolidColorPaint(new SKColor(126, 200, 227, 40)),
                Stroke = new SolidColorPaint(new SKColor(126, 200, 227, 255), 2.2f),
                GeometrySize = 0,
                LineSmoothness = 0.4
            },
            new LineSeries<double>
            {
                Name = "Up (Mbps)",
                Values = _netUpHistory,
                Fill = null,
                Stroke = new SolidColorPaint(new SKColor(255, 107, 157, 230), 2.0f),
                GeometrySize = 0,
                LineSmoothness = 0.4
            }
        ];

        PercentYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                MaxLimit = 100,
                LabelsPaint = new SolidColorPaint(new SKColor(168, 196, 204, 220)),
                SeparatorsPaint = new SolidColorPaint(new SKColor(57, 197, 187, 35))
            }
        ];

        NetworkYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(new SKColor(168, 196, 204, 220)),
                SeparatorsPaint = new SolidColorPaint(new SKColor(126, 200, 227, 35))
            }
        ];

        HiddenXAxes =
        [
            new Axis
            {
                IsVisible = false
            }
        ];

        IsPawnIoInstalled = _monitorService.IsPawnIoInstalled;
    }

    public ISeries[] CpuRamSeries { get; }
    public ISeries[] NetworkSeries { get; }
    public Axis[] PercentYAxes { get; }
    public Axis[] NetworkYAxes { get; }
    public Axis[] HiddenXAxes { get; }

    public ObservableCollection<DiskMetric> Disks { get; } = [];
    public ObservableCollection<ProcessMetric> TopProcesses { get; } = [];

    [ObservableProperty]
    private bool _isPawnIoInstalled;

    public bool ShowPawnIoBanner => !IsPawnIoInstalled;

    [ObservableProperty]
    private bool _isInstallingPawnIo;

    [ObservableProperty]
    private string _modeLabel = "Native User-Mode";

    [ObservableProperty]
    private double _cpuUsagePercent;

    [ObservableProperty]
    private string _cpuTempLabel = "—";

    [ObservableProperty]
    private string _cpuClockLabel = "—";

    [ObservableProperty]
    private string _gpuName = "—";

    [ObservableProperty]
    private string _gpuUsageLabel = "—";

    [ObservableProperty]
    private string _gpuTempLabel = "—";

    [ObservableProperty]
    private string _gpuVramLabel = "—";

    [ObservableProperty]
    private double _ramUsagePercent;

    [ObservableProperty]
    private string _ramSummaryLabel = "—";

    [ObservableProperty]
    private string _networkDownLabel = "0.0 Mbps";

    [ObservableProperty]
    private string _networkUpLabel = "0.0 Mbps";

    [ObservableProperty]
    private HardwareInventory? _inventory;

    [ObservableProperty]
    private string _inventoryText = "Loading hardware inventory...";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    partial void OnIsPawnIoInstalledChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowPawnIoBanner));
    }

    public void StartMonitoring()
    {
        if (_pollingCts is not null)
        {
            return;
        }

        IsPawnIoInstalled = _monitorService.IsPawnIoInstalled;
        var cts = new CancellationTokenSource();
        _pollingCts = cts;

        if (!_inventoryLoaded)
        {
            _ = LoadInventoryAsync(cts.Token);
        }

        _ = RunPollingLoopAsync(cts.Token);
    }

    public void StopMonitoring()
    {
        var cts = Interlocked.Exchange(ref _pollingCts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        finally
        {
            cts.Dispose();
        }
    }

    private async Task LoadInventoryAsync(CancellationToken ct)
    {
        try
        {
            var inv = await _monitorService.GetInventoryAsync(ct);
            _inventoryLoaded = true;
            await RunOnUiThreadAsync(() =>
            {
                Inventory = inv;
                InventoryText = inv.ToClipboardText();
            });
        }
        catch (OperationCanceledException)
        {
            // Navigation away cancelled inventory load.
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(MonitorViewModel), $"Failed to load hardware inventory: {ex.Message}");
        }
    }

    private async Task RunPollingLoopAsync(CancellationToken ct)
    {
        await SampleOnceAsync(ct);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await SampleOnceAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when navigating away from MonitorPage.
        }
    }

    private async Task SampleOnceAsync(CancellationToken ct)
    {
        try
        {
            var snap = await _monitorService.SampleAsync(ct);
            await RunOnUiThreadAsync(() => ApplySnapshot(snap));
        }
        catch (OperationCanceledException)
        {
            // Ignored.
        }
        catch (Exception ex)
        {
            _log.Warn(nameof(MonitorViewModel), $"Monitor sample error: {ex.Message}");
        }
    }

    private void ApplySnapshot(HardwareSnapshot snap)
    {
        IsPawnIoInstalled = _monitorService.IsPawnIoInstalled;
        ModeLabel = snap.ModeLabel;

        CpuUsagePercent = Math.Round(snap.CpuUsagePercent, 1);
        CpuTempLabel = snap.CpuTempC.HasValue ? $"{snap.CpuTempC.Value:F1} °C" : "N/A";
        CpuClockLabel = snap.CpuClockMhz.HasValue ? $"{snap.CpuClockMhz.Value:F0} MHz" : "—";

        GpuName = snap.GpuName;
        GpuUsageLabel = snap.GpuUsagePercent.HasValue ? $"{snap.GpuUsagePercent.Value:F0}%" : "N/A";
        GpuTempLabel = snap.GpuTempC.HasValue ? $"{snap.GpuTempC.Value:F1} °C" : "N/A";
        GpuVramLabel = snap.GpuVramUsedMb.HasValue && snap.GpuVramTotalMb.HasValue
            ? $"{snap.GpuVramUsedMb.Value:F0} / {snap.GpuVramTotalMb.Value:F0} MB"
            : snap.GpuVramTotalMb.HasValue
                ? $"{snap.GpuVramTotalMb.Value:F0} MB"
                : "—";

        RamUsagePercent = snap.RamTotalGb > 0
            ? Math.Round((snap.RamUsedGb / snap.RamTotalGb) * 100.0, 1)
            : 0;
        RamSummaryLabel = $"{snap.RamUsedGb:F1} / {snap.RamTotalGb:F1} GB ({RamUsagePercent:F0}%)";

        NetworkDownLabel = $"{snap.NetworkDownMbps:F2} Mbps";
        NetworkUpLabel = $"{snap.NetworkUpMbps:F2} Mbps";

        PushPoint(_cpuHistory, CpuUsagePercent);
        PushPoint(_ramHistory, RamUsagePercent);
        PushPoint(_netDownHistory, Math.Round(snap.NetworkDownMbps, 2));
        PushPoint(_netUpHistory, Math.Round(snap.NetworkUpMbps, 2));

        Disks.Clear();
        foreach (var d in snap.Disks)
        {
            Disks.Add(d);
        }

        TopProcesses.Clear();
        foreach (var p in snap.TopProcesses)
        {
            TopProcesses.Add(p);
        }
    }

    private static void PushPoint(ObservableCollection<double> series, double value)
    {
        if (series.Count >= HistoryCapacity)
        {
            series.RemoveAt(0);
        }

        series.Add(value);
    }

    private static Task RunOnUiThreadAsync(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return dispatcher.InvokeAsync(action).Task;
    }

    [RelayCommand]
    private async Task InstallPawnIoAsync()
    {
        if (IsInstallingPawnIo)
        {
            return;
        }

        IsInstallingPawnIo = true;
        StatusMessage = "Installing signed PawnIO driver via Winget...";
        try
        {
            var ok = await _monitorService.InstallPawnIoAsync(line => _log.Info("PawnIO", line));
            IsPawnIoInstalled = _monitorService.IsPawnIoInstalled;
            StatusMessage = ok
                ? "PawnIO installed! Kernel temperature/clock sensors will activate automatically."
                : "PawnIO installation failed. Check the log console for details.";
        }
        finally
        {
            IsInstallingPawnIo = false;
        }
    }

    [RelayCommand]
    private void CopyInventory()
    {
        if (string.IsNullOrWhiteSpace(InventoryText))
        {
            return;
        }

        try
        {
            Clipboard.SetText(InventoryText);
            StatusMessage = "Hardware inventory copied to clipboard.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Clipboard error: {ex.Message}";
        }
    }
}
