using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Win39.App.Resources;
using Win39.App.Skins;
using Win39.App.ViewModels;
using Win39.App.Views.Dialogs;
using Win39.Core.Services.Apps;
using Win39.Core.Services.Drivers;
using Win39.Core.Services.Monitoring;
using Win39.Core.Services.Personalization;
using Win39.Core.Services.Profiles;
using Win39.Core.Services.Settings;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            var logger = _serviceProvider?.GetService<ILogService>();
            logger?.Error(nameof(App), "Unhandled UI exception.", args.Exception);
            MessageBox.Show(
                $"Win39 encountered an unexpected error:\n\n{args.Exception.Message}\n\nDetails were written to the Win39 logs folder.",
                "Win39 — Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
            {
                var logger = _serviceProvider?.GetService<ILogService>();
                logger?.Error(nameof(App), "Unhandled domain exception.", ex);
            }
        };

        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider();

        var appPaths = _serviceProvider.GetRequiredService<AppPaths>();
        appPaths.EnsureDirectoriesExist();

        var settingsService = _serviceProvider.GetRequiredService<SettingsService>();
        var skinLoader = _serviceProvider.GetRequiredService<SkinLoaderService>();
        var skinManager = _serviceProvider.GetRequiredService<SkinManager>();
        var localization = _serviceProvider.GetRequiredService<LocalizationManager>();
        var log = _serviceProvider.GetRequiredService<ILogService>();

        var settings = settingsService.Load();
        localization.ApplyLanguage(settings.Language);
        skinManager.ApplySkin(skinLoader.GetByIdOrDefault(settings.SkinId));

        log.Info(nameof(App), $"Win39 started (Portable={appPaths.IsPortable}, DataRoot={appPaths.DataRoot}).");

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_serviceProvider is not null)
        {
            var mainVm = _serviceProvider.GetService<MainViewModel>();
            mainVm?.Dashboard.StopLiveUpdates();
            mainVm?.Monitor.StopMonitoring();
            _serviceProvider.GetService<WindowModService>()?.StopLiveDwmEnforcer();
            _serviceProvider.Dispose();
            _serviceProvider = null;
        }

        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // System & Infrastructure
        services.AddSingleton(_ => AppPaths.CreateDefault());
        services.AddSingleton<ILogService>(sp => new LogService(sp.GetRequiredService<AppPaths>()));
        services.AddSingleton<ICommandRunner, CommandRunner>();
        services.AddSingleton<IRegistryAccessor, WindowsRegistryAccessor>();
        services.AddSingleton<RestorePointService>();
        services.AddSingleton<ExplorerService>();
        services.AddSingleton<UacContextService>();

        // Settings, Skins & Localization
        services.AddSingleton<SettingsService>();
        services.AddSingleton<SkinLoaderService>();
        services.AddSingleton<SkinManager>();
        services.AddSingleton<LocalizationManager>();

        // Apps (Winget)
        services.AddSingleton<AppCatalogService>();
        services.AddSingleton<WingetService>();

        // Tweaks & Debloat
        services.AddSingleton<TweakCatalogService>();
        services.AddSingleton<TweakBackupStore>();
        services.AddSingleton<TweakEngineService>();

        // Personalization
        services.AddSingleton<NativePersonalizationService>();
        services.AddSingleton<ThirdPartyModService>();
        services.AddSingleton<SystemIconService>();
        services.AddSingleton<SystemBrandingService>();
        services.AddSingleton<CursorAndSoundService>();
        services.AddSingleton<MediaSearchService>(sp => new MediaSearchService(
            sp.GetRequiredService<AppPaths>(),
            sp.GetRequiredService<ILogService>()));
        services.AddSingleton<WindowModService>(sp => new WindowModService(
            sp.GetRequiredService<IRegistryAccessor>(),
            sp.GetRequiredService<TweakBackupStore>(),
            sp.GetRequiredService<ILogService>(),
            sp.GetRequiredService<WingetService>()));
        services.AddSingleton<WallpaperUploadService>(sp => new WallpaperUploadService(
            sp.GetRequiredService<ILogService>()));
        services.AddSingleton<WallpaperService>(sp => new WallpaperService(
            sp.GetRequiredService<ILogService>(),
            registry: sp.GetRequiredService<IRegistryAccessor>(),
            winget: sp.GetRequiredService<WingetService>(),
            runner: sp.GetRequiredService<ICommandRunner>()));
        services.AddSingleton<YasbService>(sp => new YasbService(
            sp.GetRequiredService<WingetService>(),
            sp.GetRequiredService<ILogService>()));

        // Hardware Monitor
        services.AddSingleton<IPawnIoDetector, PawnIoDetector>();
        services.AddSingleton<INativeMetricsProvider, NativeMetricsProvider>();
        services.AddSingleton<IKernelSensorProvider, LibreHardwareProvider>();
        services.AddSingleton<HardwareMonitorService>();

        // Drivers
        services.AddSingleton<DeviceInventoryService>();
        services.AddSingleton<WindowsUpdateDriverService>();
        services.AddSingleton<GpuAdvisorService>();
        services.AddSingleton<DriverBackupService>();

        // Profiles
        services.AddSingleton<ProfileService>();

        // ViewModels
        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<AppStoreViewModel>();
        services.AddSingleton<TweaksViewModel>();
        services.AddSingleton<PersonalizationViewModel>();
        services.AddSingleton<YasbViewModel>();
        services.AddSingleton<AestheticsViewModel>();
        services.AddSingleton<MediaAndWindowViewModel>();
        services.AddSingleton<WallpaperStudioViewModel>();
        services.AddSingleton<MonitorViewModel>();
        services.AddSingleton<DriversViewModel>();
        services.AddSingleton<SettingsProfilesViewModel>();
        services.AddTransient<PostInstallWizardViewModel>();
        services.AddSingleton<MainViewModel>();

        // Windows
        services.AddTransient<PostInstallWizardWindow>();
        services.AddSingleton<MainWindow>();
    }
}
