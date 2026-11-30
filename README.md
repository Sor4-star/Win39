# Win39 — Windows 11 Optimizer & Post-Install Utility

> **PT-BR:** Utilitário completo de otimização, debloat, personalização, monitoramento de hardware, gerenciamento de drivers e pós-formatação para **Windows 11 x64**, com interface **Glassmorphism** inspirada na Hatsune Miku (`39 = Mi-Ku`), troca de skins e idioma (`PT-BR / EN-US`) em tempo real.
>
> **EN:** All-in-one **Windows 11 x64** post-install, debloat, personalization, hardware monitoring, and driver management utility featuring a **Glassmorphism** WPF UI inspired by Hatsune Miku (`39 = Mi-Ku`), with live skin switching and instant `PT-BR / EN-US` localization.

---

## Features / Recursos

- **Post-Install Wizard (Assistente Pós-Instalação):** 4-step guided flow (Windows Restore Point → Winget App Preset → Debloat & Personalization Profile → Review & Apply with live progress and cancel).
- **App Store (Winget):** Curated catalog with **Essential**, **Gamer**, and **Dev** presets, live Winget search, multi-select install queue, Upgrades tab, and 1-click Winget repair (`Microsoft.DesktopAppInstaller`).
- **Debloat & System Tweaks:** **Safe**, **Balanced**, and **Gamer** profiles with automatic baseline backup (`backups/tweaks-backup.json`), optional automatic Windows System Restore Point, individual **Revert** for every reversible tweak, and global **Restore Defaults from Backup**. Protected security/update services (`WinDefend`, `wuauserv`, `TrustedInstaller`, etc.) are never disabled.
- **Windows 11 Personalization:**
  - **13 Native Win11 Toggles:** Classic Context Menu, Taskbar Left Align, Hide Widgets/Search/TaskView/Copilot, System & Apps Dark Mode, Show File Extensions/Hidden Files, Explorer This PC/Compact Mode, Disable Transparency, plus 1-click **Restart Explorer**.
  - **5 Curated Third-Party Mods:** Windhawk, TranslucentTB, ExplorerPatcher, Nilesoft Shell, and Mica For Everyone — with Winget install/uninstall, status detection, GitHub links, and compatibility warnings.
- **Hardware Monitor (Monitor de Hardware):**
  - **Native User-Mode by default (Zero Kernel Drivers / Zero Defender False Positives):** Real-time CPU, RAM, Network, Disk, Top 10 Processes, and copyable WMI Hardware Inventory with LiveChartsCore real-time graphs.
  - **Optional Signed PawnIO Telemetry:** 1-click opt-in banner to install `namazso.PawnIO` via Winget for CPU/GPU temperatures, clocks, and VRAM telemetry via `LibreHardwareMonitorLib`.
  - 1-second `PeriodicTimer` runs **only** while the Monitor page is active and pauses automatically when navigating away.
- **Drivers & Devices:** WMI PnP device inventory (errored devices pinned at top), native Windows Update Agent (WUA) driver search & install, GPU Advisor (NVIDIA NVCleanstall / AMD Adrenalin / Intel DSA), and `pnputil` driver export & restore.
- **Profiles & Portable Mode:** Export/Import JSON profiles with schema validation and warnings; portable mode activated automatically when `portable.flag` is present beside `Win39.App.exe` (stores everything under `./data/`).

---

## Miku Skins (Live-Switchable / Troca Instantânea)

| Skin | Accent | Mode |
| --- | --- | --- |
| **Classic Miku** | `#39C5BB` / `#E12885` | Dark Glass |
| **Sakura Miku** | `#FF6B9D` / `#FFB7C5` | Light Glass |
| **Snow Miku** | `#7EC8E3` / `#E0F7FA` | Dark Frosted Glass |
| **Custom JSON Skins** | Drop `*.json` files into `skins/` | Live-loaded |

---

## Security & UAC Notes / Segurança e UAC

- Win39 requests a single UAC elevation (`requireAdministrator`) at startup so registry, service, `pnputil`, and restore-point operations run cleanly without repeated prompts.
- If launched elevated under a different administrator account than the interactively signed-in user (over-the-shoulder UAC), Win39 displays a dismissible warning banner clarifying that `HKCU` tweaks target the elevated account.
- **Zero embedded vulnerable kernel drivers (`WinRing0` is never used).** Kernel sensors are strictly opt-in via the signed `PawnIO` driver.

---

## Build & Portable Publish / Compilação e Publicação

**Requirements:** Windows 11 x64, [.NET 10 SDK](https://dotnet.microsoft.com/) (`net10.0-windows`).

```powershell
# Build Release
dotnet build Win39.sln -c Release

# Run automated tests
dotnet test Win39.sln -c Release

# Publish single-file framework-dependent executable
dotnet publish src/Win39.App/Win39.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish/win-x64
```

To run in **Portable Mode**, create an empty `portable.flag` file in the same folder as `Win39.App.exe`.
