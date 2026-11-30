<div align="center">

<img src="docs/assets/banner.png" alt="Win39 Banner" width="100%" />

# Win39 — Windows 11 Optimizer, Personalization & Studio

Utilitário completo de otimização, debloat, personalização avançada, monitoramento de hardware, gerenciamento de drivers e estúdio criativo para **Windows 11 x64**, com interface **Glassmorphism** inspirada na Hatsune Miku (`39 = Mi-Ku`), troca instantânea de skins e idioma (`PT-BR / EN-US`).

[![Release](https://img.shields.io/github/v/release/Sor4-star/Win39?color=39C5BB&style=for-the-badge)](https://github.com/Sor4-star/Win39/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/Sor4-star/Win39/ci.yml?branch=main&style=for-the-badge&label=CI%20Build)](https://github.com/Sor4-star/Win39/actions/workflows/ci.yml)
[![Downloads](https://img.shields.io/github/downloads/Sor4-star/Win39/total?color=E12885&style=for-the-badge)](https://github.com/Sor4-star/Win39/releases)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![Windows 11](https://img.shields.io/badge/Windows%2011-x64-0078D6?style=for-the-badge&logo=windows)](https://www.microsoft.com/windows)
[![License: MIT](https://img.shields.io/badge/License-MIT-39C5BB?style=for-the-badge)](LICENSE)

[**Download (GitHub Releases)**](https://github.com/Sor4-star/Win39/releases/latest) • [**Recursos**](#-recursos--features) • [**Capturas de Tela**](#-capturas-de-tela--screenshots) • [**Compilação & Releases**](#-compilação-e-novos-releases)

</div>

---

## 📦 Download e Uso Rápido

Baixe a versão mais recente na página oficial de **[Releases](https://github.com/Sor4-star/Win39/releases/latest)**:

- **`Win39.App.exe`** — Executável único pronto para usar.
- **`Win39-win-x64-portable.zip`** — Pacote portátil contendo `Win39.App.exe`, `README.md`, `LICENSE` e `portable.flag` (salva configurações e backups localmente em `./data/`).

> **Requisito:** Windows 11 x64 com **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**.

---

## 📸 Capturas de Tela / Screenshots

| Painel do Sistema (`Classic Miku`) | Estúdio Wallpaper & Seletor HSV/HSB |
| :---: | :---: |
| <img src="docs/assets/screenshot-dashboard.png" alt="Painel do Sistema - Classic Miku" width="100%" /> | <img src="docs/assets/screenshot-studio.png" alt="Estúdio Wallpaper Multicamada e HSV/HSB" width="100%" /> |

| Monitor de Hardware (Sparklines Nativos) | Loja de Apps (Winget) |
| :---: | :---: |
| <img src="docs/assets/screenshot-monitor.png" alt="Monitor de Hardware em Tempo Real" width="100%" /> | <img src="docs/assets/screenshot-appstore.png" alt="Loja de Apps via Winget" width="100%" /> |

<details>
<summary><b>🌸 Visualizar Skin Sakura Miku (Troca Instantânea)</b></summary>
<br />
<img src="docs/assets/screenshot-sakura-skin.png" alt="Painel com Skin Sakura Miku" width="100%" />
</details>

---

## ✨ Recursos / Features

### 🚀 Pós-Instalação & Loja de Apps
- **Assistente Pós-Instalação (4 passos):** Ponto de Restauração do Windows → Preset de Apps (Winget) → Perfil de Debloat & Personalização → Revisão e Aplicação com barra de progresso ao vivo.
- **Loja de Apps (Winget):** Catálogo curado com **82+ aplicativos**, presets **Essenciais**, **Gamer** e **Dev**, fila de instalação múltipla, aba **Atualizações (`winget upgrade`)** e reparo em 1 clique do Winget (`Microsoft.DesktopAppInstaller`).

### 🛠️ Tweaks & Debloat Seguro
- Perfis **Safe**, **Balanced** e **Gamer** com backup automático de linha de base (`backups/tweaks-backup.json`) e opção de Ponto de Restauração.
- **Reverter** individual para cada ajuste e **Restaurar Padrões do Backup**.
- Serviços críticos de segurança e atualização (`WinDefend`, `wuauserv`, `TrustedInstaller`, etc.) são protegidos e nunca desativados.

### 🎨 Personalização Avançada & Estúdio Wallpaper
- **Ajustes Nativos do Windows 11:** Menu de contexto clássico, alinhamento da barra de tarefas, ocultação de Widgets/Busca/Visão de Tarefas/Copilot, modo escuro de Sistema e Apps, extensões de arquivo, arquivos ocultos, transparência e **Reiniciar Explorer** em 1 clique.
- **Mods de Terceiros & YASB:** Instalação e gerenciamento de Windhawk, TranslucentTB, ExplorerPatcher, Nilesoft Shell e Mica For Everyone, além de galeria integrada de **temas YASB**.
- **Ícones, Logo do Iniciar & Branding Cosmético:** Substituição guiada de logo do botão Iniciar (via Windhawk/config) e personalização cosmética de exibição de CPU, RAM, múltiplas GPUs e informações OEM.
- **Hub de Mídia Contextual (WebView2) & Mods de Janela (DWM/Mica):** Busque imagens, GIFs, cursores, sons e wallpapers animados (Tenor, Pinterest, Giphy, MoeWalls, Wallhaven, RW Designer, MyInstants) direto no app e ajuste arredondamento de cantos, backdrop Mica/Acrylic e cor de destaque DWM.
- **Estúdio Wallpaper Multicamada:**
  - Adicione **múltiplos PNGs** (locais ou da web) com remoção de fundo/chroma-key (`None`, `AutoCorner`, `RemoveBlack`, `RemoveWhite`) e controle de tolerância.
  - Adicione **múltiplos textos**, **formas geométricas** (`RoundedRect`, `Rectangle`, `Circle`, `Ellipse`, `Triangle`, `Star`, `Diamond`, `Hexagon`, `Line`) e **decorações** (`CyberGrid`, `CornerBrackets`, `Scanlines`, `BokehCircles`, `RadialGlow`, `NeonFrame`, `DiagonalStripes`, `Starfield`).
  - Controle individual de **transparência**, preenchimento, escala, rotação, brilho neon e **posicionamento interativo por arrastar e scroll** no preview.
  - **Seletor de cores HSV / HSB por sliders** com gradientes em tempo real, entrada `#RRGGBB` e atalhos rápidos.
  - Exportação em **1080p / 1440p / 4K**, aplicação na Área de Trabalho/Tela de Bloqueio e upload opcional para **Catbox**.

### 📊 Monitor de Hardware & Drivers
- **Monitor em Tempo Real:** Gráficos sparkline WPF nativos (CPU, RAM, Rede), GPUs, armazenamento, Top 10 Processos e inventário WMI copiável — rodando em **User-Mode por padrão** (zero drivers kernel vulneráveis) e com suporte opcional ao driver assinado **PawnIO** (`namazso.PawnIO`).
- **Drivers & Dispositivos:** Inventário PnP com dispositivos com erro em destaque, busca de drivers via **Windows Update Agent (WUA)**, recomendações de **GPU e Chipset** e backup/restauração via `pnputil`.

---

## 🌸 Skins & Portabilidade

| Skin | Paleta | Estilo |
| :--- | :--- | :--- |
| **Classic Miku** | `#39C5BB` / `#E12885` | Dark Glass |
| **Sakura Miku** | `#FF6B9D` / `#FFB7C5` | Light Glass |
| **Snow Miku** | `#7EC8E3` / `#E0F7FA` | Dark Frosted Glass |
| **Skins Customizadas** | Arquivos `*.json` em `skins/` | Carregamento ao vivo |

- **Idioma em Tempo Real:** Alterne instantaneamente entre `PT-BR` e `EN-US` na barra superior.
- **Modo Portátil:** Crie um arquivo vazio chamado `portable.flag` ao lado do `Win39.App.exe` (ou baixe o `.zip` portátil do Release) para manter todos os dados em `./data/`.

---

## 🔒 Segurança & UAC

- O Win39 solicita elevação UAC (`requireAdministrator`) uma única vez ao iniciar para executar alterações de registro, serviços, `pnputil` e pontos de restauração sem prompts repetidos.
- Quando iniciado como administrador sob uma conta diferente do usuário logado interativamente, exibe um banner de aviso informando o escopo de `HKCU`.
- **Zero drivers kernel vulneráveis embutidos (`WinRing0` nunca é utilizado).**

---

## 🛠️ Compilação e Novos Releases

**Pré-requisitos para desenvolvimento:** Windows 11 x64 e [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Compilar solução em Release
dotnet build Win39.sln -c Release

# Rodar todos os testes automatizados
dotnet test Win39.sln -c Release --no-build

# Gerar executável único local (x64)
dotnet publish src/Win39.App/Win39.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

### Publicando uma nova versão no GitHub Releases
O repositório inclui workflows automatizados em [`.github/workflows/ci.yml`](.github/workflows/ci.yml) e [`.github/workflows/release.yml`](.github/workflows/release.yml). Para compilar, testar e publicar um novo Release oficial automaticamente:

```powershell
git tag -a v1.0.1 -m "Win39 v1.0.1"
git push origin v1.0.1
```

---

## 📄 Licença

Distribuído sob a licença **MIT**. Veja [LICENSE](LICENSE) para mais detalhes.
