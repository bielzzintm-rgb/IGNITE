# DOSSIÊ TÉCNICO COMPLETO PARA ANÁLISE EXTERNA — IGNITE 3.1

> **Instrução sugerida para a IA avaliadora:**  
> *"Analise criticamente este dossiê técnico do aplicativo desktop Windows **IGNITE 3.1** (evolução do NEXCORE). Avalie arquitetura, segurança, UX/UI, maturidade funcional, desempenho, riscos residuais, diferenciação de mercado (vs Quick CPU, Process Lasso, MSI Afterburner, Optimizer, Driver Booster) e indique exatamente o que está excelente, o que está fraco/arriscado e qual deve ser o plano de ação prioritário para levar este software do estágio `3.1.0-dev` até um lançamento público sólido."*

---

## 1. Identidade e Propósito do Produto

- **Nome:** `IGNITE` (versão atual: `3.1.0-dev` — evolução com migração de marca a partir do `NEXCORE 2.2`, preservando namespaces internos `Nexcore.*` e migrando dados automaticamente).
- **Categoria:** Aplicativo desktop nativo para Windows focado em diagnóstico real de hardware/sistema, gerenciamento granular de CPU/energia/estacionamento, monitoramento de concorrência em jogos + live (TikTok LIVE Studio / OBS / Discord), debloat seletivo, gestão de aplicativos, central offline/WUA de drivers e recuperação transacional.
- **Proposta de valor central:** Ser transparente, seguro e auditável — **zero drivers de kernel inseguros** (sem `WinRing0`/`PawnIO`), **zero telemetria fictícia** (sensor ausente = `N/D`), **zero alterações automáticas ou silenciosas** (prévia + compatibilidade + confirmação + rollback Compare-and-Swap) e **UI não elevada (`asInvoker`)** separada de um broker administrativo mínimo.
- **Estado atual:** Compilado, testado, auditado independentemente, empacotado com instalador e versão portátil, porém classificado honestamente como **`3.1.0-dev` (não assinado / distribuição pública BLOQUEADA)** aguardando recursos externos (certificado Authenticode, VM limpa, matriz multi-fabricante e benchmarks reais em jogos).

---

## 2. Stack Tecnológica, Métricas de Código e Dependências

- **Linguagem / Runtime:** C# (`.NET 10.0.405 SDK` fixado via `global.json`, `.NET 10.0.16` LTS runtime self-contained `win-x64`).
- **Interface Gráfica:** WPF + XAML + MVVM (`CommunityToolkit.Mvvm 8.4.0`, `Microsoft.Extensions.DependencyInjection 10.0.0`). Sem Electron / Chromium / WebView2 na UI.
- **Persistência:** `Microsoft.Data.Sqlite 10.0.0` + `SQLitePCLRaw.lib.e_sqlite3 2.1.14` (SQLite modo `WAL`, `synchronous=FULL`, integridade SHA-256).
- **APIs Nativas Windows (P/Invoke / COM / Win32):**
  - `kernel32.dll`: `GetSystemTimes`, `GlobalMemoryStatusEx`, `GetSystemPowerStatus`, `GetLogicalProcessorInformationEx`, `GetSystemCpuSetInformation`.
  - `pdh.dll`: leitura nativa de GPU 3D, Video Encode, Video Decode e VRAM dedicada/compartilhada (evitando o pico de ~100 MB do `PerformanceCounterCategory`).
  - `powrprof.dll`: `PowerGetActiveScheme`, `PowerEnumerate`, `PowerReadFriendlyName`, `PowerReadACValueIndex`.
  - `setupapi.dll` + `cfgmgr32.dll`: inventário PnP 100% offline (`SetupDiGetClassDevsW`, `CM_Get_DevNode_Status` para detectar `CM_PROB 28` / `1` / outros).
  - `Microsoft.Update.Session` (COM WUA): busca somente leitura sob demanda de ofertas oficiais de drivers (com `Marshal.ReleaseComObject`).
  - `System.Management` (WMI/CIM read-only), `System.ServiceProcess.ServiceController`, `System.Diagnostics.EventLog`, `System.Net.NetworkInformation.Ping`.
- **Volume de Código Real (`Nexcore.sln`):**
  - **11 projetos** (`8` produção + `3` suítes de teste xUnit) + `2` projetos C# de referência (`FrameMath`, `Contracts31`).
  - **50 arquivos C# (`9.565` linhas)** + **8 arquivos XAML (`1.678` linhas)** = **`11.243` linhas** de código-fonte nativo.
  - **Supply chain:** `packages.lock.json` travados (`--locked-mode`), **0 vulnerabilidades NuGet diretas ou transitivas**, **0 drivers `.sys` / `WinRing0` / `PawnIO` / `LibreHardwareMonitor`**, SBOM CycloneDX 1.5 (`reports/SBOM.cdx.json`).
- **Empacotamento e Distribuição:**
  - Publicação `win-x64` self-contained (`PublishSingleFile=false`, `PublishTrimmed=false`): `IGNITE.exe` + `Ignite.AdminBroker.exe`.
  - Instalador Windows: Inno Setup `6.7.3` (`installer/IGNITE.iss` → `IGNITE_Setup_x64.exe`, `47,1 MB`, `MinVersion=10.0.19044`, `SetupLogging=yes`, ícone multi-resolução `ignite.ico` 16–256px, sem exclusão elevada de `%LOCALAPPDATA%`).
  - Portátil: `IGNITE_v3.1.0-dev_Portable_win-x64.zip` (`62,6 MB`).
  - Assinatura: `scripts/sign.ps1` com Windows SDK `SignTool 10.0.26100.0` (HTTPS RFC 3161, gate estrito que falha com exit code `1` se algum binário estiver sem assinatura válida).

---

## 3. Arquitetura da Solução (`Nexcore.sln`)

| Projeto | Responsabilidade |
|---|---|
| `Nexcore.Core` | Contratos puros (`Ignite31Contracts`, `CoreContracts`), `BrandMigrationService`, `NavigationRegistry` (9 áreas / 28 telas), `UserSettings`, `FrameStatistics`, `ExecutionPlanner`, `SafetyPolicy` (proteção + redação PII). |
| `Nexcore.Recovery` | `RecoveryJournalStore` (SQLite WAL + SHA-256 + detecção de operações interrompidas) e `CompareAndSwapRollbackEngine` (rejeita sobrescrever alterações externas). |
| `Nexcore.Hardware` | `SystemInventoryProvider`, `HardwareMetricsProvider`, `NativePdhGpuReader`, `NativeCpuTopologyReader`. |
| `Nexcore.Monitor` | `ProcessMonitorProvider` (varredura em passagem única + relógio monotônico `Stopwatch` + janela `PID+StartTime`), `AdaptiveMonitorService` (cadência adaptativa), `WorkloadBalanceAnalyzer`. |
| `Nexcore.Windows` | `PowerPlanService`, `TuningCenterService`, `DriverCenterService`, `DebloatChecklistService`, `AppInventoryService`, `GuidedOptimizationOrchestrator`, `StartupInventoryService`, `ServiceInventoryService`, `PrivacyAndRegistryService`, `StorageCleanupService`, `GamingProfileService`, `LatencyAndDiagnosticsService`. |
| `Nexcore.Benchmark` | `PresentMonCsvParser` (schema v1/v2, rejeita swapchain misto e perda ETW) e `BenchmarkSessionService` (protocolo A/B/C/D + exportação CSV). |
| `Nexcore.AdminBroker` | Processo auxiliar `Ignite.AdminBroker.exe`: NamedPipe local com `PipeSecurity` ACL restrito ao SID do usuário atual, schema JSON tipado, allowlist de 4 operações, proteção anti-replay por nonce, janela temporal, bloqueio de traversal e zero shell arbitrário. |
| `Nexcore.Desktop` | `IGNITE.exe` (WPF/MVVM, `asInvoker`), 4 temas dinâmicos, 9 áreas + rodapé, overlays `OP01`–`OP03`, modo `--smoke-test`, `--render-audit` e `--idle-bench`. |
| `Nexcore.Tests.{Unit,Integration,Security}` | 20 testes xUnit (`[Trait("Category","ReadOnly")]`) cobrindo contratos, APIs nativas Windows reais e testes adversariais de segurança. |

---

## 4. Funcionalidades e UX/UI Implementadas (9 Áreas · 20 Módulos · 28 Telas)

### Direção Visual e Acessibilidade
- **4 Temas Oficiais com troca ao vivo (`DynamicResource`)**:
  1. **Roxo (padrão IGNITE):** `#0D0B16` fundo, `#171326` superfície, `#8B5CF6` primária, `#7443DC` botão (`#6030C7` hover — contraste 7,6:1), estrelas esparsas estáticas somente no cabeçalho.
  2. **Escuro (Grafite Neutro):** `#111214` / `#1B1D20` / `#D6DAE0` botão com texto `#16181A`.
  3. **Claro:** `#F5F6F8` / `#FFFFFF` / `#303B4C` botão com texto `#FFFFFF`.
  4. **Alto Contraste (P&B):** `#000000` fundo/superfície, `#FFFFFF` bordas de `2px` e botões brancos com texto `#000000`, relevo estático, zero animação e **override automático via `SystemParameters.HighContrast`** do Windows.
- Todos os 84 tokens de cor atendem contraste WCAG AA (`>= 4,5:1` texto/botões) verificado automaticamente pelo validador Python.
- Animações leves (`150 ms`) respeitando `ClientAreaAnimation` e desligadas em Alto Contraste / modo Workload. Sons opcionais (`sound_default = false`, silenciados em jogos). Pesquisa global `Ctrl+K`.

### Mapa Funcional Completo
1. **Início (`F01`):** Banner `Pronto para analisar` + botão **Otimizar agora**; 4 cards reais (CPU, GPU/VRAM, RAM, Disco); `Atividade do sistema` (processos observados por janela monotônica + apps instalados); `Status dos drivers` (ausentes offline + estado WUA); 8 ações rápidas independentes que apenas navegam sem executar ações. *(Mapa/controles de Core Parking, energia e tuning explicitamente excluídos da Home.)*
2. **CPU (`F02`, `CP01`, `CP02`, `F20`):**
   - `F02 Visão geral CPU`: uso, clock, topologia física/lógica e janela de processos (`Total = Ativos + Ociosos + Unknown`).
   - `CP01 Estacionamento`: mapa visual por núcleo lógico (`L00..Lxx` com texto `Livre`/`Park`/`N/D` + cor/borda) alimentado por `GetSystemCpuSetInformation` + prévia isolada de `CPMINCORES`/`CPMAXCORES`.
   - `CP02 Energia`: planos nativos (`Equilibrado`, `Alto desempenho`) + prévia do perfil candidato `Máximo desempenho (CA)` (`PROCTHROTTLEMIN/MAX=100`, `PERFEPP=0`, boost OEM preservado, bateria DC e parking intactos) com validação fail-closed de 9 portões.
   - `F20 Overclock e tuning`: somente leitura; detecta fabricante de CPU/GPU e encaminha para ferramentas oficiais externas (Ryzen Master, Intel XTU, Adrenalin, NVIDIA App, Intel Graphics Software).
3. **Desempenho (`F03`, `F04`, `F05`):** GPU/VRAM/Motores 3D+Encode via PDH; Memória (disponível, commit, Standby preservado sem purge, Hard Faults/s); Processos (identidade `PID+StartTimeUtc` anti-reuso e fechamento gracioso via `CloseMainWindow` bloqueando protegidos/Session 0/próprio PID).
4. **Gaming (`F13`, `WB01`, `F14`, `F15`):** 7 cenários opt-in (Competitivo, Gravação local, Browser, Discord, TikTok LIVE Studio, OBS, Personalizado) + Live Shield passivo + detecção de conflitos (`QuickCPU`/`ISLC`); **Workload Balance Engine (`WB01`)** classificando concorrência CPU/GPU3D/Encode/VRAM/RAM/Mista/Inconclusiva; Latência ICMP cancelável com disclaimer explícito vs input lag; Benchmark PresentMon CSV v1/v2 e protocolo pareado A/B/C/D com exportação CSV.
5. **Debloat (`F07`, `DB01`, `F06`, `F08`, `F11`):** Checklist granular em 7 categorias com filtros (`Personalizado`, `Diagnóstico`, `Gaming` — apenas pré-filtram), `Selecionar todos elegíveis` preservando exclusões manuais e bloqueando protegidos/desconhecidos, plano SHA-256 invalidado ao mudar inventário; Recursos/Tarefas (`DB01`); Startup HKCU/HKLM/Pastas; Serviços SCM com árvore de dependentes; Armazenamento com limpeza anti-reparse/anti-TOCTOU (dados pessoais excluídos).
6. **Aplicativos (`F12`, `AP01`):** Inventário Win32/MSI + AppX usuário atual classificado via `AppRemovalState` (`Removable`, `ModifyOnly`, `Protected`, `Managed`, `Unknown`), protegendo `WebView2`, `Edge Update` e `XboxGameCallableUI`, e respeitando `Edge` somente via capacidade oficial.
7. **Drivers (`F19`, `DR02`–`DR05`):** Inventário PnP offline (`SetupAPI`/`CfgMgr32`), separação estrita Código 28 (sem driver) vs Código 1 (não configurado) vs outros problemas (`10/22/31/43`), busca WUA somente leitura sob demanda, atalhos oficiais (`ms-settings:windowsupdate`, `devmgmt.msc`) e histórico local exportável.
8. **Sistema (`F09`, `F10`, `F16`):** Privacidade respeitando GPO/MDM; Registry Inspector restrito a allowlist em política `deny_write`; Diagnóstico de eventos operacionais com exportação sanitizada sem PII (log de Segurança nunca lido/limpo).
9. **Recuperação (`F17`):** Journal SQLite WAL, snapshots SHA-256, motor Compare-and-Swap, retenção configurável e status da migração `NEXCORE → IGNITE`.
10. **Fluxo Guiado `Otimizar agora` (`OP01` → `OP02` → `OP03`):** Descoberta somente leitura indeterminada → Prévia congelada SHA-256 → Execução por unidades reais (`<= 99%` até terminal, cancelável, snapshot pré-execução) → Relatório Antes/Depois diferenciando dado `Real` de `Unmeasured` (`N/D`).

---

## 5. Resultados Medidos (Evidências Reais em Windows 11 Pro Build `26300` x64)

- **Hardware de teste local:** AMD Ryzen 5 2600 (6C/12T), AMD Radeon RX 6650 XT (8 GB VRAM), 23,95 GB RAM, Windows 11 Pro Build `26300` x64.
- **Compilação & Evidências (`scripts/Invoke-ReleaseEvidence.ps1`):** `dotnet restore --locked-mode` **PASS** · `dotnet build -c Release -warnaserror` **0 Avisos / 0 Erros** · **20/20 testes xUnit PASS** (3 arquivos `.trx`).
- **Validadores Estáticos & Negativos do Kit:** `check_kit.py` (38 PNGs, 48 ações, 76 ACs, 98 fontes, 20 módulos) **PASS** · `test_frame_math.py` `7/7` · `test_policy_contracts.py` `12/12` · `test_contracts31.py` `19/19` · `test_negative_gates.py` `9/9` — todos **PASS** inclusive após extração do ZIP final em pasta limpa.
- **Overhead Real em Primeiro Plano (`IGNITE.exe --idle-bench`, 15s):**
  - **CPU média:** **`0,66%`** (redução de **58,8%** frente aos `1,60%` da v2.2 após otimização de varredura de processos em passagem única).
  - **Memória:** `WorkingSet = 218,3 MB` · `Private = 159,8 MB` · `Threads = 25` · `Handles = 1924` · Exit code `0`.
- **Auditoria Visual ao Vivo (`IGNITE.exe --render-audit`):** 13 capturas reais renderizadas e verificadas (4 temas completos + CP01 + CP02 + F07 + F12 + DR02 + OP01/OP02/OP03 + F18).
- **Auditoria Independente de Código e Segurança:** Executada por auditor independente isolado — **0 Críticas**, **6 Altas** (corridas de dados, R2/TOCTOU no ciclo rápido, cópia de `-wal`/`-shm` na migração, fail-closed em AC/`CPMAXCORES`, saída estrita em `sign.ps1` e remoção de `DelTree` elevado no instalador) e **9 Médias/Baixas** — **todas as 6 Altas e correções prioritárias corrigidas, recompiladas e retestadas**.
- **Matriz dos 76 Critérios de Aceitação (`AC01`–`AC76`):** **`56 PASS` · `20 BLOCKED` · `0 FAIL`**.
- **Scorecard Interno (0–10):** Especificação **9,2/10** · Implementação Local **8,7/10** · Prontidão para Distribuição Pública **4,5/10 (BLOQUEADA)**.

---

## 6. Limitações Atuais, Riscos Residuais e Bloqueios (`BLOCKED`)

1. **Modo somente leitura / prévia em mutações de sistema (`approved: false`):** Por segurança (ausência de VM isolada para homologar mutações destrutivas sem tocar a máquina hospedeira), escrita real em planos de energia, core parking, serviços, tarefas, debloat/uninstall e instalação integrada de drivers permanece travada em modo prévia/inventário (`actions.json`, `power_profiles.json`, `driver_policy.json`, `app_removal_policy.json`). Hoje o app é um motor real de diagnóstico, auditoria, monitoramento e manutenção local segura, ainda sem mutações privilegiadas liberadas em produção.
2. **Assinatura Digital (`AC36` — BLOCKED):** Binários e instalador estão **não assinados** (`NotSigned`); o Windows SmartScreen exibirá alerta de publicador desconhecido até que um certificado Authenticode EV/OV ou Azure Artifact Signing seja usado no pipeline de 2 estágios (`scripts/sign.ps1`).
3. **Homologação em VM Limpa (`AC24`, `AC37`, `AC73` — BLOCKED):** Instalação, upgrade, desinstalação, GPO/MDM, recuperação pós-crash real e acessibilidade em DPI 100–200% / Narrator ainda não foram executados em VM limpa descartável.
4. **Hardware Multi-Fabricante (`AC74` — BLOCKED):** Testado ao vivo apenas em 1 desktop AMD (Ryzen + Radeon, 0 drivers faltantes). Falta validação em Intel híbrido (P/E cores), GPU NVIDIA, notebooks AC/DC (Modern Standby) e dispositivo PnP real com erro Código 28.
5. **Benchmarks Pareados em Jogos (`AC75` — BLOCKED):** O motor matemático e o parser PresentMon estão prontos e testados, mas ainda não há ≥5 pares reais de Valorant + jogo GPU-bound com TikTok LIVE Studio / OBS provando impacto real ou ganho.
6. **Overhead de RAM (`KI-006`):** `218,3 MB` Working Set (`159,8 MB` Private) para WPF self-contained .NET 10 está acima da meta aspiracional de `<150 MB`.
7. **Sensores Driver-Free (`KI-005`):** Temperatura de CPU/GPU retorna `N/D` em muitos sistemas por proibição deliberada de `WinRing0`/`PawnIO` — ótimo para segurança/anti-cheat, mas pode gerar expectativa frustrada em usuários acostumados com MSI Afterburner/HWMonitor se não houver integração futura com SDKs oficiais assinados dos fabricantes (ex.: NVML/ADLX).
8. **Detalhes menores de UI (`KI-007`):** `ComboBox` nativo do WPF ainda exibe popup padrão do sistema em Configurações/Benchmark.
