using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.Apps;
using Win39.Core.Services.System;

namespace Win39.Core.Services.Personalization;

public sealed class ThirdPartyModService
{
    private const string LogSource = nameof(ThirdPartyModService);

    private static readonly ThirdPartyModItem[] CuratedMods =
    [
        new(
            Id: "windhawk",
            Name: "Windhawk",
            WingetId: "RamenSoftware.Windhawk",
            GitHubUrl: "https://github.com/ramensoftware/windhawk",
            DescriptionPt: "Marketplace modular de mods para Windows 11 (barra de tarefas, menu Iniciar, relógio e estilização avançada).",
            DescriptionEn: "Modular marketplace of Windows 11 shell mods (taskbar, Start menu, clock, and advanced styling).",
            CompatibilityWarningPt: "Injeta código em processos do Windows (como explorer.exe). Atualizações cumulativas do Windows 11 podem exigir atualização dos mods.",
            CompatibilityWarningEn: "Injects code into Windows processes (such as explorer.exe). Windows 11 cumulative updates may require updating installed mods."),

        new(
            Id: "translucent-tb",
            Name: "TranslucentTB",
            WingetId: "TranslucentTB.TranslucentTB",
            GitHubUrl: "https://github.com/TranslucentTB/TranslucentTB",
            DescriptionPt: "Deixa a barra de tarefas transparente, acrílica, borrada ou dinâmica conforme o estado das janelas.",
            DescriptionEn: "Makes the Windows taskbar transparent, acrylic, blurred, or dynamic based on window state.",
            CompatibilityWarningPt: "Atualizações recentes do Windows 11 (ex: 24H2) podem ocasionalmente alterar o comportamento da transparência até a atualização do app.",
            CompatibilityWarningEn: "Recent Windows 11 updates (e.g. 24H2) may occasionally affect taskbar translucency until the app is updated."),

        new(
            Id: "explorer-patcher",
            Name: "ExplorerPatcher",
            WingetId: "valinet.ExplorerPatcher",
            GitHubUrl: "https://github.com/valinet/ExplorerPatcher",
            DescriptionPt: "Restaura a barra de tarefas clássica do Windows 10, menu Iniciar antigo e opções avançadas do Explorer.",
            DescriptionEn: "Restores the classic Windows 10 taskbar, legacy Start menu, and advanced File Explorer options.",
            CompatibilityWarningPt: "AVISO: Modifica profundamente o explorer.exe e pode causar reinícios do Explorer após grandes atualizações do Windows 11. Alguns antivírus podem gerar falso positivo.",
            CompatibilityWarningEn: "WARNING: Deeply hooks explorer.exe and may cause Explorer crash loops after major Windows 11 feature updates. Some antivirus tools may flag it as a false positive."),

        new(
            Id: "nilesoft-shell",
            Name: "Nilesoft Shell",
            WingetId: "Nilesoft.Shell",
            GitHubUrl: "https://github.com/moudey/Shell",
            DescriptionPt: "Menu de contexto moderno, rápido e totalmente personalizável para o Explorador de Arquivos do Windows 11.",
            DescriptionEn: "Modern, fast, and fully customizable context menu replacement for Windows 11 File Explorer.",
            CompatibilityWarningPt: "Substitui o menu de contexto padrão via extensão de shell. Requer reinício do Explorer após instalar ou desinstalar.",
            CompatibilityWarningEn: "Replaces the default context menu via a shell extension. Requires restarting Explorer after installing or uninstalling."),

        new(
            Id: "mica-for-everyone",
            Name: "Mica For Everyone",
            WingetId: "MicaForEveryone.MicaForEveryone",
            GitHubUrl: "https://github.com/MicaForEveryone/MicaForEveryone",
            DescriptionPt: "Aplica o efeito visual Mica/Acrylic do Windows 11 em janelas clássicas Win32 que não o suportam nativamente.",
            DescriptionEn: "Applies Windows 11 Mica/Acrylic backdrop effects to classic Win32 windows that do not support them natively.",
            CompatibilityWarningPt: "Pode causar artefatos visuais em alguns aplicativos Win32 antigos ou com barra de título customizada.",
            CompatibilityWarningEn: "May cause visual artifacts in some legacy Win32 apps or apps with custom title bars.")
    ];

    private static readonly Dictionary<string, ThirdPartyModItem> ModsById =
        CuratedMods.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);

    private readonly WingetService _winget;
    private readonly ICommandRunner _runner;
    private readonly ILogService _log;

    public ThirdPartyModService(WingetService winget, ICommandRunner runner, ILogService log)
    {
        _winget = winget ?? throw new ArgumentNullException(nameof(winget));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public IReadOnlyList<ThirdPartyModItem> GetCuratedMods() => CuratedMods;

    public async Task<IReadOnlyDictionary<string, bool>> DetectInstalledAsync(CancellationToken ct = default)
    {
        var result = CuratedMods.ToDictionary(m => m.Id, _ => false, StringComparer.OrdinalIgnoreCase);

        try
        {
            var cmd = await _runner
                .RunAsync("winget", "list --accept-source-agreements --disable-interactivity", ct: ct)
                .ConfigureAwait(false);

            var output = cmd.StandardOutput ?? string.Empty;
            if (cmd.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
            {
                foreach (var mod in CuratedMods)
                {
                    result[mod.Id] = output.Contains(mod.WingetId, StringComparison.OrdinalIgnoreCase) ||
                                     output.Contains(mod.Name, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Warn(LogSource, $"Failed to detect installed third-party mods via winget: {ex.Message}");
        }

        // Supplement winget detection with direct filesystem / WindowsApps alias checks
        foreach (var mod in CuratedMods)
        {
            if (!result[mod.Id] && IsModPresentLocally(mod.Id))
            {
                result[mod.Id] = true;
            }
        }

        return result;
    }

    private static bool IsModPresentLocally(string modId)
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var windowsApps = Path.Combine(localApp, "Microsoft", "WindowsApps");

        return modId.ToLowerInvariant() switch
        {
            "windhawk" => File.Exists(Path.Combine(pf, "Windhawk", "windhawk.exe")) ||
                          Directory.Exists(Path.Combine(progData, "Windhawk")),
            "translucent-tb" => File.Exists(Path.Combine(windowsApps, "ttb.exe")) ||
                                File.Exists(Path.Combine(windowsApps, "TranslucentTB.exe")),
            "explorer-patcher" => Directory.Exists(Path.Combine(pf, "ExplorerPatcher")) ||
                                  File.Exists(Path.Combine(winDir, "dxgi.dll")),
            "nilesoft-shell" => File.Exists(Path.Combine(pf, "Nilesoft Shell", "shell.exe")),
            "mica-for-everyone" => File.Exists(Path.Combine(windowsApps, "mfe.exe")) ||
                                   File.Exists(Path.Combine(windowsApps, "MicaForEveryone.exe")) ||
                                   File.Exists(Path.Combine(pf, "Mica For Everyone", "MicaForEveryone.exe")),
            _ => false
        };
    }

    public async Task<bool> InstallAsync(string modId, Action<string>? onLog = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(modId) || !ModsById.TryGetValue(modId, out var mod))
        {
            _log.Warn(LogSource, $"Unknown third-party mod ID '{modId}'.");
            return false;
        }

        _log.Info(LogSource, $"Installing third-party mod '{mod.Name}' ({mod.WingetId})...");
        var batchResult = await _winget
            .InstallBatchAsync([mod.WingetId], progress: null, onLog: onLog, ct: ct)
            .ConfigureAwait(false);

        return batchResult.Succeeded == 1 && batchResult.Failed == 0;
    }

    public async Task<bool> UninstallAsync(string modId, Action<string>? onLog = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(modId) || !ModsById.TryGetValue(modId, out var mod))
        {
            _log.Warn(LogSource, $"Unknown third-party mod ID '{modId}'.");
            return false;
        }

        _log.Info(LogSource, $"Uninstalling third-party mod '{mod.Name}' ({mod.WingetId})...");
        return await _winget.UninstallAsync(mod.WingetId, onLog, ct).ConfigureAwait(false);
    }
}
