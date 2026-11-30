<div align="center">

<img src="docs/assets/banner.png" alt="Win39 Banner" width="100%" />

# Win39

Utilitário desktop para **Windows 11 x64** que reúne pós-instalação via Winget, tweaks reversíveis com backup de linha de base, monitoramento de hardware, gerenciamento de drivers e estúdio de personalização em uma única interface WPF.

[![Release](https://img.shields.io/github/v/release/Sor4-star/Win39?color=39C5BB&style=flat-square)](https://github.com/Sor4-star/Win39/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/Sor4-star/Win39/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/Sor4-star/Win39/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-39C5BB?style=flat-square)](LICENSE)

[Download (Releases)](https://github.com/Sor4-star/Win39/releases/latest) • [Por que existe](#por-que-existe) • [O que ele não faz](#o-que-ele-n%C3%A3o-faz) • [Riscos conhecidos](#riscos-conhecidos-e-seguran%C3%A7a) • [Compilação](#compila%C3%A7%C3%A3o-e-releases)

</div>

---

## Por que existe

Depois de formatar ou configurar uma máquina nova com Windows 11, o processo costuma envolver dezenas de scripts soltos, instaladores manuais e ajustes de registro difíceis de reverter. O Win39 nasceu para concentrar esse fluxo em um único aplicativo transparente: instalar pacotes via `winget`, aplicar tweaks com backup prévio para reversão, inspecionar hardware/drivers e ajustar o visual do sistema sem depender de scripts obscuros.

---

## Download e Uso Rápido

Baixe a versão mais recente na página de **[Releases](https://github.com/Sor4-star/Win39/releases/latest)**:

- **`Win39.App.exe`** — Executável único pronto para uso.
- **`Win39-win-x64-portable.zip`** — Pacote portátil com `Win39.App.exe`, `README.md`, `LICENSE` e `portable.flag` (grava configurações e backups em `./data/`).

> **Requisito:** Windows 11 x64 com **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**.

---

## Capturas de Tela

| Painel do Sistema (`Classic Miku`) | Estúdio Wallpaper & Seletor HSV/HSB |
| :---: | :---: |
| <img src="docs/assets/screenshot-dashboard.png" alt="Painel do Sistema - Classic Miku" width="100%" /> | <img src="docs/assets/screenshot-studio.png" alt="Estúdio Wallpaper Multicamada e HSV/HSB" width="100%" /> |

| Monitor de Hardware (Sparklines Nativos) | Loja de Apps (Winget) |
| :---: | :---: |
| <img src="docs/assets/screenshot-monitor.png" alt="Monitor de Hardware em Tempo Real" width="100%" /> | <img src="docs/assets/screenshot-appstore.png" alt="Loja de Apps via Winget" width="100%" /> |

<details>
<summary><b>Visualizar Skin Sakura Miku (troca instantânea)</b></summary>
<br />
<img src="docs/assets/screenshot-sakura-skin.png" alt="Painel com Skin Sakura Miku" width="100%" />
</details>

---

## Recursos Principais

- **Assistente Pós-Instalação (4 passos):** Criação de Ponto de Restauração do Windows, seleção de apps via Winget, perfil de tweaks/personalização e aplicação com log ao vivo.
- **Loja de Apps (Winget):** Catálogo curado com 82+ aplicativos, presets (`Essenciais`, `Gamer`, `Dev`), fila de instalação, aba de atualizações (`winget upgrade`) e reparo do `Microsoft.DesktopAppInstaller`.
- **Tweaks e Debloat Reversíveis:** Perfis `Safe`, `Balanced` e `Gamer` com gravação de linha de base em `tweaks-backup.json` (somente chaves/serviços presentes no catálogo podem ser revertidos).
- **Personalização & Estúdio Wallpaper:** Ajustes nativos do Windows 11, integração com Windhawk / TranslucentTB / YASB, branding cosmético, hub de mídia embutido (WebView2) e compositor multicamada com exportação em 1080p/1440p/4K.
- **Monitor de Hardware & Drivers:** Sparklines WPF nativos em user-mode (CPU, RAM, rede), inventário PnP, consulta via Windows Update Agent (`WUA`) e backup/restauração via `pnputil`.
- **Skins e Idiomas:** `Classic Miku`, `Sakura Miku`, `Snow Miku`, skins customizadas em `skins/*.json` e alternância ao vivo entre `PT-BR` e `EN-US`.

---

## O que ele NÃO faz

- **Não desativa proteções críticas do Windows:** Serviços como `WinDefend`, `WdNisSvc`, `Sense`, `SecurityHealthService`, `wuauserv` e `TrustedInstaller` são bloqueados contra desativação.
- **Não envia telemetria própria:** O aplicativo não possui analytics, rastreamento ou coleta de dados em segundo plano.
- **Não faz upload nem altera configs externas sem aviso:** Envio de imagens para o `catbox.moe`, aplicação de temas comunitários do YASB e instalação de pacotes Winget fora do catálogo em perfis importados exigem confirmação explícita.
- **Não carrega driver kernel por padrão:** O monitoramento usa métricas user-mode nativas do Windows; a biblioteca `LibreHardwareMonitorLib` (`0.9.6`) só é acionada se o driver assinado **PawnIO** (`namazso.PawnIO`) estiver instalado no sistema.

---

## Riscos Conhecidos e Segurança

- **Elevação UAC (`requireAdministrator`):** O app solicita privilégios administrativos ao iniciar para alterar registro, serviços, `pnputil` e pontos de restauração. Quando executado sob uma conta admin diferente do usuário interativo, um banner alerta sobre o escopo de `HKCU`.
- **Binário não assinado:** Como o `.exe` ainda não possui certificado de assinatura de código, o Windows SmartScreen pode exibir aviso na primeira execução. Confira o arquivo `.sha256` publicado em cada Release.
- **Persistência opcional no logon (`Win39-CpuBranding`):** Se você ativar a opção de persistir o nome cosmético da CPU no logon, o Win39 cria a tarefa agendada `Win39-CpuBranding` com `/RL HIGHEST` apontando para `cpu-branding.ps1` em `%ProgramData%\Win39\backups\` (protegido por ACL de administrador fora do modo portátil). Ao restaurar o nome da CPU, a tarefa e o script são removidos.
- **Armazenamento protegido de backups:** Fora do modo portátil, o arquivo `tweaks-backup.json` fica em `%ProgramData%\Win39\backups\` com ACL restrita a `Administrators` e `SYSTEM`, e o revert valida cada entrada contra o `tweaks-catalog.json`.
- **Navegador embutido (WebView2):** A navegação é restrita a uma lista de domínios dos portais de mídia (`tenor.com`, `pinterest.com`, `pinimg.com`, `giphy.com`, `rw-designer.com`, `myinstants.com`, `moewalls.com`, `wallhaven.cc`), com DevTools desabilitado e popups bloqueados.
- **YASB sem elevação:** Temas YASB são aceitos apenas de `https://raw.githubusercontent.com/amnweb/yasb-themes/...` após confirmação, e o processo `yasb.exe` é reiniciado sem elevação via `explorer.exe`.

---

## Como foi feito

Este projeto foi desenvolvido com auxílio de IA (**Gemini** no **Antigravity**), com geração inicial de arquitetura, serviços e interface acompanhada, revisada e testada no repositório pelo autor.

Posteriormente, o código passou por uma revisão dedicada de segurança e qualidade, resultando no endurecimento de:
- armazenamento e validação do `tweaks-backup.json` contra o catálogo;
- execução de processos via `ArgumentList` e validação estrita de IDs do Winget;
- restrição de URLs e reinicialização sem elevação do YASB;
- bloqueio de domínios e desativação do DevTools no WebView2 embutido;
- gravação do script de logon da CPU em arquivo protegido por ACL.

---

## Compilação e Releases

**Pré-requisitos:** Windows 11 x64 e [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Compilar solução em Release
dotnet build Win39.sln -c Release

# Rodar todos os testes automatizados
dotnet test Win39.sln -c Release --no-build

# Gerar executável único local (x64)
dotnet publish src/Win39.App/Win39.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```

Os workflows em [`.github/workflows/ci.yml`](.github/workflows/ci.yml) e [`.github/workflows/release.yml`](.github/workflows/release.yml) automatizam build, testes, geração do `.exe` / `.zip` portátil, checksum SHA-256 e atestação de proveniência (`attest-build-provenance`) ao publicar uma tag `v*`.

---

## Licença

Distribuído sob a licença **MIT**. Veja [LICENSE](LICENSE) para mais detalhes.
