using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Win39.Core.Models;
using Win39.Core.Services.System;
using Win39.Core.Services.Tweaks;

namespace Win39.Core.Services.Personalization;

public sealed class NativePersonalizationService
{
    private const string LogSource = nameof(NativePersonalizationService);

    private const string Hkcu = "HKCU";
    private const string ClassicContextMenuRootSubKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    private const string ClassicContextMenuInprocSubKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
    private const string ExplorerAdvancedSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string SearchSubKey = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private sealed record PersonalizationSpec(
        PersonalizationItem Item,
        string Hive,
        string SubKey,
        string ValueName,
        string ValueKind,
        int? EnabledDWord,
        int? DisabledDWord,
        bool IsClassicContextMenu = false);

    private static readonly PersonalizationSpec[] Specs =
    [
        new(
            new PersonalizationItem(
                "classic-context-menu",
                "Menu de Contexto Clássico (Win10)",
                "Classic Context Menu (Win10)",
                "Restaura o menu de clique direito completo do Windows 10 sem precisar clicar em 'Mostrar mais opções'.",
                "Restores the full Windows 10 right-click context menu without needing 'Show more options'.",
                "Explorer",
                RequiresExplorerRestart: true),
            Hkcu,
            ClassicContextMenuInprocSubKey,
            string.Empty,
            "String",
            EnabledDWord: null,
            DisabledDWord: null,
            IsClassicContextMenu: true),

        new(
            new PersonalizationItem(
                "taskbar-align-left",
                "Alinhar Barra de Tarefas à Esquerda",
                "Align Taskbar Left",
                "Move os ícones da barra de tarefas do centro para o canto esquerdo.",
                "Moves taskbar icons from the center to the left corner.",
                "Taskbar",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "TaskbarAl",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "hide-widgets",
                "Ocultar Botão de Widgets",
                "Hide Widgets Button",
                "Remove o ícone de Widgets da barra de tarefas.",
                "Removes the Widgets icon from the taskbar.",
                "Taskbar",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "TaskbarDa",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "hide-search",
                "Ocultar Caixa de Pesquisa",
                "Hide Taskbar Search",
                "Oculta a barra ou ícone de pesquisa da barra de tarefas.",
                "Hides the search box or icon from the taskbar.",
                "Taskbar",
                RequiresExplorerRestart: false),
            Hkcu,
            SearchSubKey,
            "SearchboxTaskbarMode",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "hide-taskview",
                "Ocultar Visão de Tarefas",
                "Hide Task View Button",
                "Remove o botão de Visão de Tarefas (áreas de trabalho virtuais) da barra de tarefas.",
                "Removes the Task View (virtual desktops) button from the taskbar.",
                "Taskbar",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "ShowTaskViewButton",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "hide-copilot-button",
                "Ocultar Botão do Copilot",
                "Hide Copilot Button",
                "Remove o botão do Copilot da barra de tarefas.",
                "Removes the Copilot button from the taskbar.",
                "Taskbar",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "ShowCopilotButton",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "dark-mode-system",
                "Modo Escuro do Sistema",
                "System Dark Mode",
                "Ativa o tema escuro na barra de tarefas, menu Iniciar e elementos do sistema.",
                "Enables dark theme for the taskbar, Start menu, and system UI.",
                "Theme",
                RequiresExplorerRestart: false),
            Hkcu,
            PersonalizeSubKey,
            "SystemUsesLightTheme",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "dark-mode-apps",
                "Modo Escuro para Aplicativos",
                "Apps Dark Mode",
                "Ativa o tema escuro como padrão para aplicativos compatíveis.",
                "Enables dark theme by default for supported applications.",
                "Theme",
                RequiresExplorerRestart: false),
            Hkcu,
            PersonalizeSubKey,
            "AppsUseLightTheme",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "show-file-extensions",
                "Mostrar Extensões de Arquivos",
                "Show File Extensions",
                "Exibe as extensões de tipos de arquivos conhecidos no Explorador de Arquivos.",
                "Shows file extensions for known file types in File Explorer.",
                "Explorer",
                RequiresExplorerRestart: true),
            Hkcu,
            ExplorerAdvancedSubKey,
            "HideFileExt",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1),

        new(
            new PersonalizationItem(
                "show-hidden-files",
                "Mostrar Arquivos Ocultos",
                "Show Hidden Files",
                "Exibe arquivos e pastas ocultos no Explorador de Arquivos.",
                "Shows hidden files and folders in File Explorer.",
                "Explorer",
                RequiresExplorerRestart: true),
            Hkcu,
            ExplorerAdvancedSubKey,
            "Hidden",
            "DWord",
            EnabledDWord: 1,
            DisabledDWord: 2),

        new(
            new PersonalizationItem(
                "explorer-open-this-pc",
                "Abrir Explorador em 'Este Computador'",
                "Open Explorer to 'This PC'",
                "Faz o Explorador de Arquivos abrir diretamente em Este Computador em vez da Página Inicial.",
                "Opens File Explorer directly to This PC instead of Home.",
                "Explorer",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "LaunchTo",
            "DWord",
            EnabledDWord: 1,
            DisabledDWord: 2),

        new(
            new PersonalizationItem(
                "explorer-compact-mode",
                "Modo Compacto no Explorador",
                "Explorer Compact Mode",
                "Reduz o espaçamento entre itens nas listas do Explorador de Arquivos.",
                "Reduces spacing between items in File Explorer lists.",
                "Explorer",
                RequiresExplorerRestart: false),
            Hkcu,
            ExplorerAdvancedSubKey,
            "UseCompactMode",
            "DWord",
            EnabledDWord: 1,
            DisabledDWord: 0),

        new(
            new PersonalizationItem(
                "disable-transparency",
                "Desativar Efeitos de Transparência",
                "Disable Transparency Effects",
                "Desativa transparência Mica/Acrylic para visual mais sólido e melhor desempenho em GPUs integradas.",
                "Disables Mica/Acrylic transparency for a cleaner look and better performance on integrated GPUs.",
                "Theme",
                RequiresExplorerRestart: false),
            Hkcu,
            PersonalizeSubKey,
            "EnableTransparency",
            "DWord",
            EnabledDWord: 0,
            DisabledDWord: 1)
    ];

    private static readonly Dictionary<string, PersonalizationSpec> SpecsById =
        Specs.ToDictionary(s => s.Item.Id, StringComparer.OrdinalIgnoreCase);

    private readonly IRegistryAccessor _registry;
    private readonly TweakBackupStore _backupStore;
    private readonly ExplorerService _explorer;
    private readonly ILogService _log;

    public NativePersonalizationService(
        IRegistryAccessor registry,
        TweakBackupStore backupStore,
        ExplorerService explorer,
        ILogService log)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backupStore = backupStore ?? throw new ArgumentNullException(nameof(backupStore));
        _explorer = explorer ?? throw new ArgumentNullException(nameof(explorer));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public IReadOnlyList<PersonalizationItem> GetItems() =>
        Specs.Select(s => s.Item).ToArray();

    public Task<IReadOnlyDictionary<string, bool>> DetectStatesAsync()
    {
        var states = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var spec in Specs)
        {
            states[spec.Item.Id] = DetectSpecState(spec);
        }

        return Task.FromResult<IReadOnlyDictionary<string, bool>>(states);
    }

    public async Task ApplyAsync(
        string id,
        bool enabled,
        bool restartExplorer = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ct.ThrowIfCancellationRequested();

        if (!SpecsById.TryGetValue(id, out var spec))
        {
            throw new ArgumentException($"Unknown personalization item ID '{id}'.", nameof(id));
        }

        RecordBaselineIfMissing(spec);

        if (spec.IsClassicContextMenu)
        {
            if (enabled)
            {
                _registry.WriteValue(spec.Hive, spec.SubKey, string.Empty, string.Empty, "String");
            }
            else
            {
                _registry.DeleteKeyTree(spec.Hive, ClassicContextMenuRootSubKey);
            }
        }
        else
        {
            var targetValue = enabled ? spec.EnabledDWord!.Value : spec.DisabledDWord!.Value;
            _registry.WriteValue(spec.Hive, spec.SubKey, spec.ValueName, targetValue, spec.ValueKind);
        }

        _log.Info(LogSource, $"Applied personalization '{spec.Item.Id}' = {enabled}.");

        if (restartExplorer)
        {
            await _explorer.RestartExplorerAsync(ct).ConfigureAwait(false);
        }
    }

    private bool DetectSpecState(PersonalizationSpec spec)
    {
        if (spec.IsClassicContextMenu)
        {
            return _registry.KeyExists(spec.Hive, spec.SubKey);
        }

        var snapshot = _registry.ReadValue(spec.Hive, spec.SubKey, spec.ValueName);
        if (!snapshot.Exists || !TryToInt32(snapshot.Value, out var current))
        {
            return false;
        }

        return current == spec.EnabledDWord!.Value;
    }

    private void RecordBaselineIfMissing(PersonalizationSpec spec)
    {
        var backupKey = $"reg:{spec.Hive}\\{spec.SubKey}::{spec.ValueName}";
        var current = _registry.ReadValue(spec.Hive, spec.SubKey, spec.ValueName);
        var originalJson = current.Exists ? JsonSerializer.Serialize(current.Value) : null;

        _backupStore.RecordBaselineIfMissing(
            backupKey,
            new TweakBaselineEntry(
                backupKey,
                "Registry",
                current.Exists,
                originalJson,
                current.ValueKind ?? spec.ValueKind,
                DateTime.UtcNow));
    }

    private static bool TryToInt32(object? value, out int result)
    {
        switch (value)
        {
            case int i:
                result = i;
                return true;
            case long l when l is >= int.MinValue and <= int.MaxValue:
                result = (int)l;
                return true;
            case string s:
                return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
            default:
                result = 0;
                return false;
        }
    }
}
