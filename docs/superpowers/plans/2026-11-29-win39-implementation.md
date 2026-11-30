# Win39 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build **Win39**, a portable Windows 11 post-install desktop utility in C# / .NET 10 WPF featuring an App Store (Winget), reversible Debloat & Optimizations, Native + Third-Party Personalization, Hardware Monitoring (Native + PawnIO opt-in), Driver Management, JSON Profiles, PT-BR/EN-US localization, and a Hatsune Miku–inspired Glassmorphism UI with live-switchable skins (*Classic Miku*, *Sakura Miku*, *Snow Miku*, and custom JSON skins).

**Architecture:** Modular Clean MVVM split into `Win39.Core` (pure testable Windows services, models, catalogs, and parsers), `Win39.App` (WPF + WPF-UI Fluent/Acrylic Glassmorphism shell, `SkinManager`, `LiveChartsCore`, ViewModels, and Views), and `Win39.Tests` (xUnit test suite covering all core logic without requiring destructive OS changes).

**Tech Stack:** C# / .NET 10 (`net10.0-windows`), WPF, `WPF-UI`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `LiveChartsCore.SkiaSharpView.WPF`, `LibreHardwareMonitorLib`, `System.Management`, Windows Update COM (`Microsoft.Update.Session` late-bound), `pnputil`, `winget`, xUnit.

**Spec:** [docs/superpowers/specs/2026-11-29-win39-design.md](../specs/2026-11-29-win39-design.md)

## Global Constraints

- Target platform: Windows 11 x64 (`net10.0-windows`), .NET 10 SDK (`10.0.402`).
- Single UAC elevation at startup via `app.manifest` (`requireAdministrator`); assumes interactive user is local Administrator, showing a startup warning if elevated token differs from interactive session user.
- Persistence: `%AppData%\Win39\` by default, automatically switching to `./data/` beside `Win39.exe` when `portable.flag` exists.
- Never remove or disable Windows Defender, Windows Update core, or Edge WebView2; all tweaks must record baseline state before modifying and support individual + global revert.
- Hardware monitoring defaults to 100% user-mode native metrics (zero Defender false positives); `LibreHardwareMonitorLib` kernel sensors only activate when signed **PawnIO** is detected or installed via opt-in button.
- Bilingual UI (`PT-BR` and `EN-US`) with live switching; 3 built-in skins (*Classic Miku* `#39C5BB`, *Sakura Miku* `#FF6B9D`, *Snow Miku* `#7EC8E3`) + custom `skins/*.json`, using only original geometric XAML/SVG motifs and `FluentSystemIcons` (no copyrighted assets).

## Review Focus

1. **Winget CLI output quirks:** Spinner characters (`-`, `\`, `|`, `/`), progress bars, localized headers, or missing `winget.exe` must never crash `WingetOutputParser` or produce malformed package IDs (pinned in Task 3).
2. **Baseline preservation on repeated tweak toggles:** Applying a tweak twice must never overwrite the original pre-Win39 value in `backups/tweaks-backup.json` (pinned in Task 4).
3. **Corrupt or invalid custom skin JSON:** Malformed JSON or invalid hex brushes in `skins/*.json` must be safely ignored with a log warning and fallback to *Classic Miku* (pinned in Task 2).
4. **PawnIO absent or blocked by HVCI:** `HardwareMonitorService` must stay in native user-mode without throwing exceptions or returning `NaN`/uninitialized metrics (pinned in Task 6).
5. **Profile JSON with unknown IDs or corrupt schema:** Importing a profile containing unknown app/tweak IDs must report warnings and still load valid entries; invalid JSON must return a structured error without throwing unhandled exceptions (pinned in Task 8).

---

### Task 1: Solution Scaffolding, Git Repo & Core System Infrastructure

**Files:**
- Create: `.gitignore`
- Create: `Win39.sln`
- Create: `src/Win39.Core/Win39.Core.csproj`
- Create: `src/Win39.Core/Services/System/AppPaths.cs`
- Create: `src/Win39.Core/Services/System/LogService.cs`
- Create: `src/Win39.Core/Services/System/ICommandRunner.cs`
- Create: `src/Win39.Core/Services/System/CommandRunner.cs`
- Create: `src/Win39.Core/Services/System/UacContextService.cs`
- Create: `src/Win39.App/Win39.App.csproj`
- Create: `src/Win39.App/app.manifest`
- Create: `tests/Win39.Tests/Win39.Tests.csproj`
- Test: `tests/Win39.Tests/SystemInfrastructureTests.cs`

**Interfaces:**
- Consumes: .NET 10 SDK (`net10.0-windows`)
- Produces:
  - `AppPaths(string baseDirectory, string appDataDirectory)` with `DataRoot`, `SettingsFile`, `BackupsDirectory`, `ProfilesDirectory`, `SkinsDirectory`, `LogsDirectory`, `IsPortable`
  - `ILogService`: `event Action<LogEntry> EntryAdded`, `IReadOnlyList<LogEntry> RecentEntries`, `void Info(string source, string message)`, `void Warn(string source, string message)`, `void Error(string source, string message, Exception? ex = null)`
  - `ICommandRunner`: `Task<CommandResult> RunAsync(string fileName, string arguments, Action<string>? onOutput = null, CancellationToken ct = default)`
  - `CommandResult(int ExitCode, string StandardOutput, string StandardError)`
  - `UacContextService`: `UacContextInfo GetContextInfo()` returning `(bool IsElevated, string TokenUser, string? InteractiveUser, bool IsOverTheShoulderMismatch)`

- [ ] **Step 1: Initialize Git repository, solution, and projects**

Initialize git in `c:\Users\Sora\Desktop\Win39`, add standard `.NET`/Visual Studio `.gitignore`, create `Win39.sln`, `Win39.Core` (`net10.0-windows`, `System.Management`), `Win39.App` (`net10.0-windows`, `UseWPF=true`, `WPF-UI`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `LiveChartsCore.SkiaSharpView.WPF`, `app.manifest` with `requireAdministrator`), and `Win39.Tests` (xUnit referencing `Win39.Core`).

- [ ] **Step 2: Write failing tests in `tests/Win39.Tests/SystemInfrastructureTests.cs`**

```csharp
[Fact]
public void AppPaths_UsesPortableDirectory_WhenPortableFlagExists()
{
    var tempBase = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempBase);
    File.WriteAllText(Path.Combine(tempBase, "portable.flag"), "");
    try
    {
        var paths = new AppPaths(tempBase, @"C:\FakeAppData");
        Assert.True(paths.IsPortable);
        Assert.Equal(Path.Combine(tempBase, "data"), paths.DataRoot);
    }
    finally { Directory.Delete(tempBase, true); }
}

[Fact]
public void AppPaths_UsesAppData_WhenPortableFlagMissing()
{
    var tempBase = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(tempBase);
    try
    {
        var paths = new AppPaths(tempBase, @"C:\FakeAppData");
        Assert.False(paths.IsPortable);
        Assert.Equal(Path.Combine(@"C:\FakeAppData", "Win39"), paths.DataRoot);
    }
    finally { Directory.Delete(tempBase, true); }
}

[Fact]
public void LogService_StoresEntriesAndRaisesEvent()
{
    var tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    try
    {
        var paths = new AppPaths(tempDir, tempDir);
        var logger = new LogService(paths);
        LogEntry? received = null;
        logger.EntryAdded += e => received = e;
        logger.Info("Core", "Hello Win39");
        Assert.NotNull(received);
        Assert.Equal("Hello Win39", received!.Message);
        Assert.Single(logger.RecentEntries);
    }
    finally { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
}
```

- [ ] **Step 3: Run tests to verify they fail**

Run: `dotnet test tests/Win39.Tests/Win39.Tests.csproj`
Expected: FAIL (types `AppPaths`, `LogService` not defined).

- [ ] **Step 4: Implement `AppPaths`, `LogService`, `ICommandRunner`, `CommandRunner`, and `UacContextService`**

Implement each file in `src/Win39.Core/Services/System/`. `CommandRunner` uses `ProcessStartInfo` with `UseShellExecute = false`, `CreateNoWindow = true`, UTF-8 redirected stdout/stderr, and cooperative cancellation killing the process tree. `UacContextService` compares `WindowsIdentity.GetCurrent().Name` against WMI `Win32_ComputerSystem.UserName` (safely catching WMI failures).

- [ ] **Step 5: Run tests and build**

Run: `dotnet test tests/Win39.Tests/Win39.Tests.csproj`
Expected: PASS (3 passed, 0 failed).

- [ ] **Step 6: Commit**

```bash
git add .gitignore Win39.sln docs/ src/ tests/
git commit -m "chore: scaffold Win39 solution and core system infrastructure"
```

---

### Task 2: Skins Engine (`Classic Miku`, `Sakura Miku`, `Snow Miku` + Custom JSON), Settings & Localization

**Files:**
- Create: `src/Win39.Core/Models/SkinDefinition.cs`
- Create: `src/Win39.Core/Models/AppSettings.cs`
- Create: `src/Win39.Core/Services/Settings/SettingsService.cs`
- Create: `src/Win39.Core/Services/Settings/SkinLoaderService.cs`
- Create: `src/Win39.App/Skins/ClassicMiku.xaml`
- Create: `src/Win39.App/Skins/SakuraMiku.xaml`
- Create: `src/Win39.App/Skins/SnowMiku.xaml`
- Create: `src/Win39.App/Skins/SkinManager.cs`
- Create: `src/Win39.App/Resources/Strings.pt-BR.xaml`
- Create: `src/Win39.App/Resources/Strings.en-US.xaml`
- Create: `src/Win39.App/Resources/LocalizationManager.cs`
- Test: `tests/Win39.Tests/SkinsAndSettingsTests.cs`

**Interfaces:**
- Consumes: `AppPaths`, `ILogService`
- Produces:
  - `SkinDefinition(string Id, string DisplayName, bool IsLightTheme, string BackgroundHex, string SurfaceHex, string CardHex, string BorderHex, string AccentPrimaryHex, string AccentSecondaryHex, string TextPrimaryHex, string TextSecondaryHex, bool IsBuiltIn)`
  - `SkinLoaderService`: `IReadOnlyList<SkinDefinition> LoadAllSkins()`, `SkinDefinition GetByIdOrDefault(string? id)`
  - `SettingsService`: `AppSettings Load()`, `void Save(AppSettings settings)`
  - `SkinManager`: `void ApplySkin(SkinDefinition skin)` (replaces active skin `ResourceDictionary` in `Application.Current.Resources.MergedDictionaries` without restart)
  - `LocalizationManager`: `void ApplyLanguage(string cultureCode)` (`"pt-BR"` or `"en-US"`)

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/SkinsAndSettingsTests.cs`**

Include tests for:
- `SkinLoaderService_IncludesThreeBuiltInSkins_WithExactSpecColors` (`classic-miku` `#39C5BB`, `sakura-miku` `#FF6B9D`, `snow-miku` `#7EC8E3`).
- `SkinLoaderService_LoadsValidCustomSkinJson` (writes a valid `.json` into `paths.SkinsDirectory` and verifies it is loaded).
- `SkinLoaderService_SkipsCorruptOrInvalidHexSkinJson_AndFallsBackToClassicMiku` *(Review Focus #3)*.
- `SettingsService_RoundTripsSettingsJson`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter SkinsAndSettingsTests`
Expected: FAIL.

- [ ] **Step 3: Implement `SkinDefinition`, `AppSettings`, `SettingsService`, `SkinLoaderService`, and WPF `SkinManager` / `LocalizationManager` / XAML dictionaries**

`SkinLoaderService` validates all hex color fields against `^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$`, logs a warning and skips invalid files, and falls back to `classic-miku` in `GetByIdOrDefault`. Define `Strings.pt-BR.xaml` and `Strings.en-US.xaml` with matching keys for navigation, dashboard, modules, and common actions.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter SkinsAndSettingsTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add Miku skin engine, settings persistence, and PT-BR/EN-US localization"
```

---

### Task 3: App Store Engine (`AppCatalogService`, `WingetOutputParser`, `WingetService`)

**Files:**
- Create: `src/Win39.Core/Models/AppItem.cs`
- Create: `src/Win39.Core/Data/apps-catalog.json` (embedded resource, ~45 curated Win11 apps across 7 categories + presets `Essential`, `Gamer`, `Dev`)
- Create: `src/Win39.Core/Services/Apps/AppCatalogService.cs`
- Create: `src/Win39.Core/Services/Apps/WingetOutputParser.cs`
- Create: `src/Win39.Core/Services/Apps/WingetService.cs`
- Test: `tests/Win39.Tests/WingetAndCatalogTests.cs`

**Interfaces:**
- Consumes: `ICommandRunner`, `ILogService`
- Produces:
  - `AppItem(string Id, string Name, string Category, string DescriptionPt, string DescriptionEn, string[] Presets, string? InstalledVersion = null, string? AvailableVersion = null)`
  - `AppCatalogService`: `IReadOnlyList<AppItem> GetCuratedApps()`, `IReadOnlyList<string> GetPresetAppIds(string presetName)`
  - `WingetOutputParser`: `IReadOnlyList<WingetPackageRow> ParseTable(string rawOutput)`
  - `WingetService`:
    - `Task<WingetStatus> CheckStatusAsync(CancellationToken ct = default)`
    - `Task<bool> RepairOrBootstrapAsync(Action<string>? onLog = null, CancellationToken ct = default)`
    - `Task<IReadOnlyList<WingetPackageRow>> SearchAsync(string query, CancellationToken ct = default)`
    - `Task<IReadOnlyList<WingetPackageRow>> GetUpgradesAsync(CancellationToken ct = default)`
    - `Task<BatchOperationResult> InstallBatchAsync(IEnumerable<string> packageIds, IProgress<BatchProgress>? progress = null, Action<string>? onLog = null, CancellationToken ct = default)`
    - `Task<BatchOperationResult> UpgradeBatchAsync(IEnumerable<string> packageIds, IProgress<BatchProgress>? progress = null, Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/WingetAndCatalogTests.cs`**

Include tests for:
- `AppCatalogService_LoadsCuratedAppsAndPresets` (verifies all 7 categories and `Essential`/`Gamer`/`Dev` presets are non-empty and every preset ID exists in the catalog).
- `WingetOutputParser_ParsesSearchOutputWithSpinnersAndProgressNoise` *(Review Focus #1)* — tests input containing `- \ | /` spinner frames, `████████` progress bars, separator dashes `---`, and valid rows.
- `WingetOutputParser_ParsesLocalizedUpgradeTable_AndIgnoresFooterLines` *(Review Focus #1)* — tests Portuguese/English headers (`Nome`, `Id`, `Versão`, `Disponível`) and trailing summary lines (`2 upgrades available.`).
- `WingetService_InstallBatchAsync_RunsSequentialWingetCommandsAndReportsProgress` (using fake `ICommandRunner`).

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter WingetAndCatalogTests`
Expected: FAIL.

- [ ] **Step 3: Implement `apps-catalog.json`, `AppCatalogService`, `WingetOutputParser`, and `WingetService`**

Mark `apps-catalog.json` as `<EmbeddedResource>` in `Win39.Core.csproj`. `WingetOutputParser` locates the dashed separator line (`----`), infers column boundaries from the header line directly above it (supporting both EN and PT-BR column names), filters out lines without a valid Winget ID (`Publisher.Package` format), and skips summary footers. `WingetService` passes `--accept-package-agreements --accept-source-agreements --disable-interactivity`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter WingetAndCatalogTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add Winget app store catalog, parser, and batch installer"
```

---

### Task 4: Debloat & Optimizations Engine (Tweaks, Backup/Revert & Restore Point)

**Files:**
- Create: `src/Win39.Core/Models/TweakItem.cs`
- Create: `src/Win39.Core/Data/tweaks-catalog.json` (embedded resource, ~28 safe reversible Win11 tweaks across 5 categories, tagged with profiles `Safe`, `Balanced`, `Gamer`)
- Create: `src/Win39.Core/Services/System/IRegistryAccessor.cs`
- Create: `src/Win39.Core/Services/System/WindowsRegistryAccessor.cs`
- Create: `src/Win39.Core/Services/System/RestorePointService.cs`
- Create: `src/Win39.Core/Services/Tweaks/TweakBackupStore.cs`
- Create: `src/Win39.Core/Services/Tweaks/TweakCatalogService.cs`
- Create: `src/Win39.Core/Services/Tweaks/TweakEngineService.cs`
- Test: `tests/Win39.Tests/TweakEngineTests.cs`

**Interfaces:**
- Consumes: `AppPaths`, `ICommandRunner`, `ILogService`
- Produces:
  - `IRegistryAccessor`: `RegistryValueSnapshot? ReadValue(string hive, string subKey, string valueName)`, `void WriteValue(string hive, string subKey, string valueName, object value, string valueKind)`, `void DeleteValue(string hive, string subKey, string valueName)`
  - `RestorePointService`: `Task<bool> CreateRestorePointAsync(string description, Action<string>? onLog = null, CancellationToken ct = default)`
  - `TweakBackupStore`: `void RecordBaselineIfMissing(string key, TweakBaselineEntry entry)`, `TweakBaselineEntry? GetBaseline(string key)`, `IReadOnlyDictionary<string, TweakBaselineEntry> GetAll()`
  - `TweakEngineService`:
    - `IReadOnlyList<TweakItem> GetAllTweaks()`
    - `Task<IReadOnlyDictionary<string, bool>> DetectStatesAsync(CancellationToken ct = default)`
    - `Task<BatchOperationResult> ApplyTweaksAsync(IEnumerable<string> tweakIds, bool createRestorePoint = true, Action<string>? onLog = null, CancellationToken ct = default)`
    - `Task<bool> RevertTweakAsync(string tweakId, Action<string>? onLog = null, CancellationToken ct = default)`
    - `Task<BatchOperationResult> RevertAllFromBackupAsync(Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/TweakEngineTests.cs`**

Include tests for:
- `TweakCatalogService_ContainsOnlySafeReversibleTweaks_NoDefenderOrUpdateCoreDisable`.
- `TweakBackupStore_PreservesOriginalBaseline_WhenAppliedTwice` *(Review Focus #2)* — first apply records original value `1`, second apply must keep `1` (not overwrite with tweaked value `0`).
- `TweakEngineService_ApplyAndRevertRegistryTweak_RestoresExactOriginalState` (using in-memory fake `IRegistryAccessor`, including case where value did not exist before and must be deleted on revert).
- `TweakEngineService_DetectStatesAsync_ReflectsCurrentRegistryValues`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter TweakEngineTests`
Expected: FAIL.

- [ ] **Step 3: Implement `tweaks-catalog.json`, `WindowsRegistryAccessor`, `RestorePointService`, `TweakBackupStore`, `TweakCatalogService`, and `TweakEngineService`**

Support tweak action kinds: `Registry`, `AppxRemove`, `ServiceStartMode` (only `Manual`, never `Disabled` on critical services), `PowerPlan`, and `TempCleanup`. `RestorePointService` enables System Restore on `C:\` via PowerShell `Enable-ComputerRestore` if needed and calls `Checkpoint-Computer -Description ... -RestorePointType MODIFY_SETTINGS`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter TweakEngineTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add reversible debloat/tweaks engine with baseline backup and restore points"
```

---

### Task 5: Personalization Engine (Native Win11 + Third-Party Mods)

**Files:**
- Create: `src/Win39.Core/Models/PersonalizationItem.cs`
- Create: `src/Win39.Core/Models/ThirdPartyModItem.cs`
- Create: `src/Win39.Core/Services/System/ExplorerService.cs`
- Create: `src/Win39.Core/Services/Personalization/NativePersonalizationService.cs`
- Create: `src/Win39.Core/Services/Personalization/ThirdPartyModService.cs`
- Test: `tests/Win39.Tests/PersonalizationTests.cs`

**Interfaces:**
- Consumes: `IRegistryAccessor`, `TweakBackupStore`, `WingetService`, `ICommandRunner`, `ILogService`
- Produces:
  - `ExplorerService`: `Task RestartExplorerAsync(CancellationToken ct = default)`
  - `NativePersonalizationService`:
    - `IReadOnlyList<PersonalizationItem> GetItems()` (Classic Win10 Context Menu, Taskbar Left/Center, Hide Widgets/Search/TaskView/Copilot, Dark Mode System & Apps, Show File Extensions, Show Hidden Files, Open Explorer to This PC, Compact Mode, Visual Effects/Transparency)
    - `Task<IReadOnlyDictionary<string, bool>> DetectStatesAsync()`
    - `Task ApplyAsync(string id, bool enabled, bool restartExplorer = false, CancellationToken ct = default)`
  - `ThirdPartyModService`:
    - `IReadOnlyList<ThirdPartyModItem> GetCuratedMods()` (`Windhawk`, `TranslucentTB`, `ExplorerPatcher`, `Nilesoft Shell`, `MicaForEveryone`)
    - `Task<IReadOnlyDictionary<string, bool>> DetectInstalledAsync(CancellationToken ct = default)`
    - `Task<bool> InstallAsync(string modId, Action<string>? onLog = null, CancellationToken ct = default)`
    - `Task<bool> UninstallAsync(string modId, Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/PersonalizationTests.cs`**

Include tests for:
- `NativePersonalizationService_TogglesClassicContextMenuAndExplorerSettings` (verifies exact Win11 CLSID `{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32` and `HideFileExt` registry writes + baseline backup).
- `ThirdPartyModService_ReturnsFiveCuratedMods_WithWingetIdsAndCompatibilityWarnings`.
- `ThirdPartyModService_InstallCallsWingetWithExactModPackageId`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter PersonalizationTests`
Expected: FAIL.

- [ ] **Step 3: Implement `ExplorerService`, `NativePersonalizationService`, and `ThirdPartyModService`**

Ensure `ExplorerService.RestartExplorerAsync` terminates `explorer` gracefully and launches `explorer.exe` without leaving the shell dead. Each `ThirdPartyModItem` includes `WingetId`, `GitHubUrl`, `CompatibilityWarningPt`, `CompatibilityWarningEn`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter PersonalizationTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add native Win11 personalization and third-party mods manager"
```

---

### Task 6: Hardware Monitoring Engine (Native User-Mode + PawnIO Opt-In)

**Files:**
- Modify: `src/Win39.Core/Win39.Core.csproj` (add `LibreHardwareMonitorLib` package)
- Create: `src/Win39.Core/Models/HardwareSnapshot.cs`
- Create: `src/Win39.Core/Services/Monitoring/IPawnIoDetector.cs`
- Create: `src/Win39.Core/Services/Monitoring/PawnIoDetector.cs`
- Create: `src/Win39.Core/Services/Monitoring/NativeMetricsProvider.cs`
- Create: `src/Win39.Core/Services/Monitoring/LibreHardwareProvider.cs`
- Create: `src/Win39.Core/Services/Monitoring/HardwareMonitorService.cs`
- Test: `tests/Win39.Tests/HardwareMonitorTests.cs`

**Interfaces:**
- Consumes: `WingetService`, `ILogService`
- Produces:
  - `HardwareSnapshot` (CpuUsagePercent, CpuTempC?, CpuClockMhz?, GpuName, GpuUsagePercent?, GpuTempC?, GpuVramUsedMb?, GpuVramTotalMb?, RamUsedGb, RamTotalGb, DiskMetrics[], NetworkDownMbps, NetworkUpMbps, TopProcesses[], bool IsPawnIoActive, string ModeLabel)
  - `HardwareInventory` (Cpu, Gpu, Motherboard, Bios, RamSummary, Disks[], OsBuild, `string ToClipboardText()`)
  - `HardwareMonitorService`:
    - `bool IsPawnIoInstalled { get; }`
    - `Task<HardwareInventory> GetInventoryAsync(CancellationToken ct = default)`
    - `Task<HardwareSnapshot> SampleAsync(CancellationToken ct = default)`
    - `Task<bool> InstallPawnIoAsync(Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/HardwareMonitorTests.cs`**

Include tests for:
- `HardwareMonitorService_UsesNativeModeWithoutInitializingKernelSensors_WhenPawnIoMissing` *(Review Focus #4)* — fake `IPawnIoDetector` returns `false`; verifies `SampleAsync` succeeds, `IsPawnIoActive == false`, `CpuUsagePercent` is finite (never `NaN`), and `LibreHardwareProvider` is never opened.
- `HardwareMonitorService_FallsBackToNativeMode_WhenLibreHardwareThrowsHvciError` *(Review Focus #4)* — fake provider throws `UnauthorizedAccessException`; verifies `SampleAsync` still returns valid native snapshot and logs a warning.
- `HardwareInventory_ToClipboardText_FormatsAllSpecsCleanly`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter HardwareMonitorTests`
Expected: FAIL.

- [ ] **Step 3: Implement `PawnIoDetector`, `NativeMetricsProvider`, `LibreHardwareProvider`, and `HardwareMonitorService`**

`PawnIoDetector` checks `HKLM\SYSTEM\CurrentControlSet\Services\PawnIO` (read-only). `NativeMetricsProvider` reads CPU/Disk via `PerformanceCounter`, RAM via P/Invoke `GlobalMemoryStatusEx`, Network via `NetworkInterface.GetAllNetworkInterfaces()` delta, and Top 10 processes via `Process.GetProcesses()`. `InstallPawnIoAsync` installs `namazso.PawnIO` via `WingetService` (or opens official GitHub release fallback) and refreshes detection.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter HardwareMonitorTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add hardware monitoring with native mode and PawnIO opt-in"
```

---

### Task 7: Drivers Engine (WMI Inventory, Windows Update API, GPU Advisor & `pnputil` Backup)

**Files:**
- Create: `src/Win39.Core/Models/DriverDevice.cs`
- Create: `src/Win39.Core/Models/DriverUpdateItem.cs`
- Create: `src/Win39.Core/Models/GpuRecommendation.cs`
- Create: `src/Win39.Core/Services/Drivers/DeviceInventoryService.cs`
- Create: `src/Win39.Core/Services/Drivers/WindowsUpdateDriverService.cs`
- Create: `src/Win39.Core/Services/Drivers/GpuAdvisorService.cs`
- Create: `src/Win39.Core/Services/Drivers/DriverBackupService.cs`
- Test: `tests/Win39.Tests/DriversServiceTests.cs`

**Interfaces:**
- Consumes: `ICommandRunner`, `WingetService`, `ILogService`
- Produces:
  - `DeviceInventoryService`: `Task<IReadOnlyList<DriverDevice>> ScanDevicesAsync(CancellationToken ct = default)` (sorted with `HasError` / `ConfigManagerErrorCode != 0` first)
  - `WindowsUpdateDriverService`: `Task<IReadOnlyList<DriverUpdateItem>> SearchDriverUpdatesAsync(CancellationToken ct = default)`, `Task<DriverInstallResult> InstallUpdatesAsync(IEnumerable<string> updateIds, Action<string>? onLog = null, CancellationToken ct = default)`
  - `GpuAdvisorService`: `IReadOnlyList<GpuRecommendation> AnalyzeAdapters(IEnumerable<string> adapterNames)` (detects NVIDIA → NVCleanstall Winget ID `TechPowerUp.NVCleanstall` + official URL; AMD → Adrenalin URL; Intel → `Intel.IntelDriverAndSupportAssistant` + URL)
  - `DriverBackupService`: `Task<CommandResult> ExportDriversAsync(string targetFolder, Action<string>? onLog = null, CancellationToken ct = default)`, `Task<CommandResult> RestoreDriversAsync(string sourceFolder, Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/DriversServiceTests.cs`**

Include tests for:
- `GpuAdvisorService_DetectsNvidiaAmdIntelAdapters_AndIgnoresBasicDisplayAdapter`.
- `DriverBackupService_ExportDriversAsync_InvokesPnpUtilWithQuotedTargetPath`.
- `DriverBackupService_RestoreDriversAsync_ValidatesFolderContainsInfFilesBeforeRunningPnpUtil`.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter DriversServiceTests`
Expected: FAIL.

- [ ] **Step 3: Implement `DeviceInventoryService`, `WindowsUpdateDriverService`, `GpuAdvisorService`, and `DriverBackupService`**

`WindowsUpdateDriverService` uses late-bound COM `Type.GetTypeFromProgID("Microsoft.Update.Session")` (`IsInstalled=0 and Type='Driver'`) so no external PIA DLL is needed. `DriverBackupService` creates target directory on export and checks for `*.inf` before calling `pnputil /add-driver`.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter DriversServiceTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add driver inventory, Windows Update driver search, GPU advisor, and pnputil backup"
```

---

### Task 8: Profiles Engine (JSON Export/Import & Batch Execution)

**Files:**
- Create: `src/Win39.Core/Models/ProfileData.cs`
- Create: `src/Win39.Core/Services/Profiles/ProfileService.cs`
- Test: `tests/Win39.Tests/ProfileServiceTests.cs`

**Interfaces:**
- Consumes: `AppCatalogService`, `TweakCatalogService`, `NativePersonalizationService`, `WingetService`, `TweakEngineService`, `ILogService`
- Produces:
  - `ProfileData(string SchemaVersion, string Name, DateTime CreatedUtc, string? SkinId, string? Language, List<string> AppIds, List<string> TweakIds, Dictionary<string, bool> PersonalizationStates)`
  - `ProfileLoadResult(bool Success, ProfileData? Profile, IReadOnlyList<string> Warnings, string? ErrorMessage)`
  - `ProfileService`:
    - `Task ExportAsync(string filePath, ProfileData profile, CancellationToken ct = default)`
    - `Task<ProfileLoadResult> ImportAsync(string filePath, CancellationToken ct = default)`
    - `Task<BatchOperationResult> ApplyProfileAsync(ProfileData profile, bool createRestorePoint = true, IProgress<BatchProgress>? progress = null, Action<string>? onLog = null, CancellationToken ct = default)`

- [ ] **Step 1: Write failing tests in `tests/Win39.Tests/ProfileServiceTests.cs`**

Include tests for:
- `ProfileService_ExportAndImport_RoundTripsAllFields`.
- `ProfileService_Import_ReportsWarningsForUnknownIds_AndKeepsValidEntries` *(Review Focus #5)*.
- `ProfileService_Import_ReturnsStructuredError_OnCorruptJson` *(Review Focus #5)*.

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test --filter ProfileServiceTests`
Expected: FAIL.

- [ ] **Step 3: Implement `ProfileData` and `ProfileService`**

Use `System.Text.Json` with indented formatting and schema version `"1.0"`. Validate IDs against curated catalogs (unknown Winget IDs are allowed with an informational note since users may add custom Winget IDs; unknown tweak/personalization IDs are skipped with warnings).

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test --filter ProfileServiceTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/ tests/
git commit -m "feat: add JSON profile export, validation, import, and batch runner"
```

---

### Task 9: WPF Glassmorphism UI, All Module Views, Post-Install Wizard & Release Packaging

**Files:**
- Create: `src/Win39.App/App.xaml` & `src/Win39.App/App.xaml.cs` (DI container wiring all `Win39.Core` services + ViewModels, loads saved Skin & Language, checks `UacContextService`)
- Create: `src/Win39.App/Resources/GlassStyles.xaml` (Glassmorphism card styles, glowing accent borders, pills, buttons, toggles, custom scrollbars, original `39` / sakura / snow vector motifs)
- Create: `src/Win39.App/Controls/GlassCard.xaml(.cs)` & `LogConsoleControl.xaml(.cs)`
- Create: `src/Win39.App/ViewModels/MainViewModel.cs`
- Create: `src/Win39.App/ViewModels/DashboardViewModel.cs`
- Create: `src/Win39.App/ViewModels/AppStoreViewModel.cs`
- Create: `src/Win39.App/ViewModels/TweaksViewModel.cs`
- Create: `src/Win39.App/ViewModels/PersonalizationViewModel.cs`
- Create: `src/Win39.App/ViewModels/MonitorViewModel.cs`
- Create: `src/Win39.App/ViewModels/DriversViewModel.cs`
- Create: `src/Win39.App/ViewModels/SettingsProfilesViewModel.cs`
- Create: `src/Win39.App/ViewModels/PostInstallWizardViewModel.cs`
- Create: `src/Win39.App/Views/MainWindow.xaml(.cs)` (Win11 Acrylic/Mica backdrop, custom titlebar with Skin selector + `PT-BR/EN-US` toggle, UAC warning banner, left sidebar, collapsible Log Console drawer)
- Create: `src/Win39.App/Views/Pages/DashboardPage.xaml(.cs)`
- Create: `src/Win39.App/Views/Pages/AppStorePage.xaml(.cs)`
- Create: `src/Win39.App/Views/Pages/TweaksPage.xaml(.cs)`
- Create: `src/Win39.App/Views/Pages/PersonalizationPage.xaml(.cs)`
- Create: `src/Win39.App/Views/Pages/MonitorPage.xaml(.cs)` (`LiveChartsCore` real-time CPU/RAM/Network charts + PawnIO opt-in banner + Top Processes + Copyable Inventory)
- Create: `src/Win39.App/Views/Pages/DriversPage.xaml(.cs)`
- Create: `src/Win39.App/Views/Pages/SettingsProfilesPage.xaml(.cs)`
- Create: `src/Win39.App/Views/Dialogs/PostInstallWizardWindow.xaml(.cs)` (4-step wizard: Restore Point → App Preset → Debloat/Personalization Profile → Review & Apply)
- Create: `README.md` (PT-BR + EN overview, features, skins showcase, build/publish instructions)

**Interfaces:**
- Consumes: All services and models from Tasks 1–8 via DI.
- Produces: Complete runnable `Win39.App.exe` (and portable `win-x64` publish build).

- [ ] **Step 1: Implement `App.xaml(.cs)`, DI container, `GlassStyles.xaml`, reusable controls, and `MainWindow`**

Configure `WindowBackdropType.Acrylic` (fallback `Mica`), live Skin dropdown (`Classic Miku`, `Sakura Miku`, `Snow Miku` + loaded custom skins), live `PT-BR / EN-US` toggle, sidebar navigation, and collapsible `LogConsoleControl` bound to `ILogService`.

- [ ] **Step 2: Implement all ViewModels and Pages (`Dashboard`, `AppStore`, `Tweaks`, `Personalization`, `Monitor`, `Drivers`, `SettingsProfiles`) + `PostInstallWizardWindow`**

Ensure `MonitorViewModel` starts its 1-second `PeriodicTimer` only while `MonitorPage` is active and pauses when navigating away. Ensure all long-running operations (`Winget`, `Tweaks`, `WUApi`, `pnputil`, `Wizard`) run asynchronously with busy indicators, cancellation, and live log streaming.

- [ ] **Step 3: Build full solution and run entire test suite**

Run: `dotnet build Win39.sln -c Release && dotnet test Win39.sln -c Release`
Expected: 0 build errors, 0 failed tests.

- [ ] **Step 4: Verify portable publish output and write `README.md`**

Run: `dotnet publish src/Win39.App/Win39.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/win-x64`
Expected: `publish/win-x64/Win39.App.exe` created cleanly with 0 errors.

- [ ] **Step 5: Commit**

```bash
git add src/ README.md
git commit -m "feat: build Win39 WPF Glassmorphism UI, all module views, wizard, and portable publish"
```
