# IGNITE 6.0 (Revisão Fontes) — Resultados de Testes e Evidências Reais

- **Data UTC:** 2026-12-19
- **Ambiente de teste (Host real Windows):**
  - SO: `Microsoft Windows 11 Pro (Build 26300)` x64
  - CPU: `AMD Ryzen 5 2600 Six-Core Processor` (`6C / 12T`, base oficial `3,40 GHz`, boost de fábrica até `3,90 GHz`)
  - RAM: `24 GB` (`23,9 GB` utilizáveis)
  - GPU: `8,0 GB VRAM` (monitoramento driver-free / user-mode)
  - SDK: `.NET 10.0.405 LTS` (`net10.0-windows`)
  - Instalador: `Inno Setup 6.7.3` (`ISCC.exe`)
  - Python: `3.13.17`

## 1. Resumo Consolidado dos Gates Executados

| Gate / Suíte | Estado | Evidência objetiva |
|---|---|---|
| Validador oficial do kit 6.0 (`python validation/run_60_fontes.py`) | **PASS** | `EXIT=0` no kit 6.0 puro (`196` avaliações sintéticas + revisão documental de fontes) |
| Compilação Release (`dotnet build Nexcore.sln -c Release -warnaserror`) | **PASS** | `12/12` projetos compilados, `0` avisos, `0` erros |
| Testes Unitários (`Nexcore.Tests.Unit`) | **PASS** | `69/69` aprovados (`0` falhas, `0` ignorados) — inclui contratos 3.1, 4.0, 5.1, 5.5, 6.0 e matriz de 18 perfis de compatibilidade (`CompatibilityMatrixTests`) |
| Testes de Segurança Adversariais (`Nexcore.Tests.Security`) | **PASS** | `59/59` aprovados (`0` falhas, `0` ignorados) — inclui regressões P0-1..P0-4 e P2-5 do Broker 6.0, Drivers 0 WUA, SvcHost read-only e Updater 6.0 |
| Testes de Integração Windows (`Nexcore.Tests.Integration`) | **PASS** | `20/20` aprovados (`0` falhas, `0` ignorados) — inclui servidor HTTP loopback ECDSA P-256 end-to-end, SQLite WAL, cofre AES-GCM+DPAPI, ETW FPS, WMI storage, SCM e PowrProf read-only |
| Auditoria NuGet CVE (`dotnet list package --vulnerable --include-transitive`) | **PASS** | `0` pacotes vulneráveis em todos os `12` projetos |
| Publicação self-contained `win-x64` (`IGNITE.exe` + `Ignite.AdminBroker.exe`) | **PASS** | `FileVersion=6.0.0.0`, `FORBIDDEN_DRIVERS=0`, `DRIVER_CFG=True`, `UPDATE_CFG=True` |
| Auto-verificação do Broker (`Ignite.AdminBroker.exe --self-check`) | **PASS** | `IGNITE AdminBroker v6.0.0 | Protocol=1 | AllowlistedOps=36 | Mode=TypedVerifiedDispatch` |
| Captura live de UI (`IGNITE.exe --render-audit`) | **PASS** | `EXIT=0`, `23/23` PNGs reais em `reports/screenshots/ignite60_*.png` (inclui 4 temas + modo compacto `900×700`) |
| Benchmark de ociosidade (`IGNITE.exe --idle-bench`, 2 rodadas reais) | **PASS** | Run 1: UI 15s `2,02% CPU / 110,4 MB WS / RenderP95 26,5 ms`, Bandeja 10s `0,55% CPU / 83,0 MB WS`<br>Run 2: UI 15s `2,87% CPU / 112,4 MB WS / RenderP95 26,0 ms`, Bandeja 10s `0,60% CPU / 81,2 MB WS` |
| Curadoria de fontes externas (`SRC6-01..11`) | **PARTIAL / BLOCKED** | `7/7` vídeos YouTube inspecionados ao vivo via navegador autorizado (`https://www.youtube.com` verificado pelo host) + `Windows10DebloaterGUI.ps1` analisado estaticamente (1.487 linhas); `Pack Lite Xerife Tech.exe` (`15/15` entradas ZIP criptografadas) **BLOCKED** por falta de senha autorizada ou scripts em texto puro |
| Assinatura digital Authenticode comercial (`SignTool`) | **BLOCKED** | Sem certificado comercial EV/OV ou Azure Trusted Signing; binários gerados como build de desenvolvimento não assinado |
| Feeds HTTPS públicos assinados (App Updater, Catálogo Drivers, ClamAV) | **BLOCKED** | Infraestrutura de servidor/chaves de produção ainda não provisionada pelo proprietário (`configured: false` fail-closed) |
| Testes em VM Windows limpa sem SDK (`Windows Sandbox`, Win11 Enterprise 24H2 Build 26100, 4 GB RAM, offline) | **PASS** | `6/6 PASS` (`reports/clean_vm_sandbox/CLEAN_VM_SUMMARY.json`): instalação silenciosa (`0` `.sys`), Broker `--self-check`, `IGNITE.exe --compat-audit` (`all_probes_succeeded=true`, `is_vm=true`, `0` WUA, degradação `N/D` sem sensores), upgrade in-place preservando SQLite WAL e desinstalação limpa |
| Hardware físico externo (Intel/NVIDIA/Notebook bateria/Win10 LTSC/ARM64) e benchmarks em jogos reais (A/B/C/D + TikTok LIVE) | **BLOCKED / NOT RUN** | Requer equipamentos físicos adicionais e sessão real de jogo + transmissão |

## 2. Evidências Reais Observadas nas Capturas de Tela (`reports/screenshots/`)
- `ignite60_01_home_purple.png`: Telemetria sincronizada real (`CPU 26% 6C/12T`, `GPU 6% VRAM 1,2/8,0 GB`, `RAM 40% 9,6/23,9 GB`, `Disco ativo 0%` vs `Armazenamento C: 93%`), loader global inferior esquerdo (`100%`), versão `IGNITE / v6.0` e barra de status `IGNITE v6.0.0-dev • Windows 11 Pro (Build 26300)`.
- `ignite60_05_f20.png`: Especificação oficial `AMD Ryzen 5 2600` (`Frequência base 3,40 GHz`, `Boost de fábrica até 3,90 GHz`, `Frequência agora 3,73 GHz (observado)`) + presets nativos PowrProf + comparador de planos.
- `ignite60_06_dr06.png`: Catálogo independente IGNITE (`Servidor ainda não configurado`), prova explícita **`Consultas automáticas ao Windows Update: 0 • Dispositivos locais: 219 (0 ausentes)`**, importação local `.inf/.cat` e consulta opcional ao Windows Update separada.
- `ignite60_11_f07.png`: Inventário completo real de **296 serviços Windows** (`0` selecionáveis elegíveis nesta máquina, `28` já ajustados, `55` protegidos), provando `Desativado → Manter` e nomes em português simples.
- `ignite60_12_f16.png`: Diagnóstico real de Hibernação (`Hibernação desativada — espaço já liberado`) e Agrupamento de serviços (`Somente leitura`, `Personalizado — serviços agrupados • 42 processos • 985 MB`, zero botão de escrita).
- `ignite60_23_f07_compact_900x700.png`: Sidebar compacta de `68 DIP` com ícones, mini-loader `100%` inferior esquerdo, zero sobreposição ou corte na Top Bar e no Debloat 6.0.
