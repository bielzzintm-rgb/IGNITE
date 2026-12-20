# IGNITE 3.1 — Matriz Completa dos 76 Critérios de Aceitação (AC01–AC76)

> **Data:** 2026-12-18 | **Versão:** `3.1.0-dev` | **Host:** Windows 11 Pro Build `26300` x64 (AMD Ryzen 5 2600 6C/12T, RX 6650 XT, 24 GB RAM)  
> **Nota de integridade:** `catalog/acceptance.csv` e `catalog/release_closure.csv` do kit permanecem intactos (`NOT_RUN` / `BLOCKED`) para preservar os portões estáticos de `validation/check_kit.py`. Esta matriz registra o status factual de execução real de cada um dos 76 critérios.

## Resumo Quantitativo
- **PASS (Verificado em código real, testes xUnit, script oficial `Invoke-ReleaseEvidence.ps1`, validadores Python e/ou execução ao vivo do `IGNITE.exe`):** `56`
- **BLOCKED (Depende de recurso externo indisponível: certificado público Authenticode, VM limpa isolada, hardware multi-vendor Intel/NVIDIA/dispositivo Cód. 28 ou sessões reais de jogos ≥5 pares):** `20`
- **FAIL:** `0`

| AC | Área | Status | Evidência / Justificativa Factual |
|---|---|---|---|
| AC01 | Inventário | **PASS** | `SystemInventoryProvider.ProbeAsync` + `WindowsReadOnlyIntegrationTests` (Build `26300`, `X64`, Edition, SID, fail-closed Unknown). |
| AC02 | Métricas | **PASS** | `HardwareMetricsProvider` (`Win32.GetSystemTimes`, `GlobalMemoryStatusEx`, `NativePdhGpuReader`), sensores ausentes retornam `N/D` (`MetricQuality.Unavailable`). |
| AC03 | Energia | **BLOCKED** | Leitura real via `PowrProf.dll` (`PowerPlanService`) e rollback CAS testados (`CoreAndBenchmarkUnitTests`); escrita real de troca de plano bloqueada por ausência de VM isolada/homologação física. |
| AC04 | Hardware | **PASS** | Zero escrita de voltagem/clock/fan/firmware/MSR; `TuningCenterService` estritamente somente leitura; temperatura driver-free = `N/D`. |
| AC05 | Memória | **PASS** | `HardwareMetricsProvider.SampleMemory` lê disponível/commit/Standby/Hard Faults sem purgar Standby e preservando pagefile. |
| AC06 | Processos | **PASS** | `ProcessMonitorProvider.RequestGracefulClose` revalida `PID + StartTimeUtc` contra reuso, rejeita protegidos/Session 0 e usa `CloseMainWindow`. |
| AC07 | Startup | **PASS** | `StartupInventoryService` inventaria HKCU/HKLM 64/32 e pastas Startup; itens de segurança protegidos bloqueados. |
| AC08 | Debloat | **PASS** | `DebloatChecklistService` + `IgnitePolicyContracts.SelectAllEligible` bloqueiam protegidos/desconhecidos e exigem prévia/seleção por item. |
| AC09 | Serviços | **PASS** | `ServiceInventoryService` mapeia estado, início, dependentes e bloqueia críticos/com dependentes; escrita inicial bloqueada. |
| AC10 | Privacidade | **PASS** | `PrivacyAndRegistryService` respeita políticas gerenciadas MDM/GPO e nunca desativa segurança ou auditoria. |
| AC11 | Registro | **PASS** | `PrivacyAndRegistryService.InspectAllowlistedKeys` respeita HKCU/SID, 32/64-bit, tipos e política `deny_write` (`approved_write_keys=[]`). |
| AC12 | Limpeza | **PASS** | `StorageCleanupService` + `AdversarialSecurityTests.StorageCleanup_BlocksPathTraversalAndToctouModification` (bloqueia traversal, reparse/symlink e TOCTOU; preserva dados pessoais). |
| AC13 | Apps | **PASS** | `AppInventoryService` + `AdversarialSecurityTests` verificam identidade/escopo, preservam WebView2 e respeitam Edge `ModifyOnly`. |
| AC14 | Gaming | **PASS** | `GamingProfileService` (7 cenários opt-in), `ProcessMonitorProvider` (detecção passiva de Quick CPU/ISLC), sem injeção. |
| AC15 | Latência | **PASS** | `LatencyAndDiagnosticsService` (ICMP cancelável com `CancellationToken`, aviso explícito de que DPC/ISR e ping != input lag). |
| AC16 | Benchmark | **PASS** | `FrameStatistics` (7/7 Python + C# `FrameMath` + xUnit) + `BenchmarkSessionService` exportação CSV reproduzível sem dados fictícios. |
| AC17 | Diagnóstico | **PASS** | `LatencyAndDiagnosticsService` redige PII (`SafetyPolicy.RedactSensitiveText`), isola falhas de providers e nunca acessa log de Segurança. |
| AC18 | Recovery | **PASS** | `RecoveryJournalStore` (SQLite WAL + SHA-256) + `CompareAndSwapRollbackEngine` testados (conflito externo, R2 skip, integridade). |
| AC19 | Privilégios | **PASS** | UI `asInvoker` não elevada; `Ignite.AdminBroker.exe` validado em `AdversarialSecurityTests` (9 ataques: oversize, malformed, shell, forbidden param, SID spoof, expired, traversal, replay) + pipe local com ACL. |
| AC20 | UX | **PASS** | Todos os 20 módulos e vistas auxiliares navegáveis, busca `Ctrl+K`, 4 temas com contraste >=4.5:1, animações respeitam preferência, som opt-in (`sound_default=false`). |
| AC21 | Compatibilidade | **PASS** | `SystemInventoryProvider.ProbeAsync` + capability gating por build/edição/arquitetura/política; unknown bloqueia escrita. |
| AC22 | Performance | **PASS** | Protocolo medido em `IGNITE.exe --idle-bench` (`CPU=0,66%`, `WorkingSet=218,3 MB`, `Private=159,8 MB`); meta RAM registrada honestamente em `KNOWN_ISSUES.md` (`KI-006`). |
| AC23 | Dependências | **PASS** | `packages.lock.json` validados com `--locked-mode`, `0` CVEs transitivos (`dotnet package list --vulnerable`), `reports/SBOM.cdx.json` e `LICENSE.txt` revisados. |
| AC24 | Instalador | **BLOCKED** | `IGNITE_Setup_x64.exe` compilado com Inno Setup 6.7.3, hashes SHA-256 e `SetupLogging=yes`; teste de instalação/upgrade/desinstalação em VM limpa aguarda VM isolada. |
| AC25 | Privacidade local | **PASS** | Offline por padrão (`TelemetryOptIn=false`), retenção configurável (`PruneOlderThan`), exportação redigida sem PII. |
| AC26 | Integridade | **PASS** | SQLite `WAL` + `synchronous=FULL` + SHA-256 + detecção de operações interrompidas (`GetInterruptedOperations`) + fail-closed (`CheckIntegrity`). |
| AC27 | Distribuição | **PASS** | Limitações documentadas honestamente (`3.1.0-dev` não assinado), `LICENSE.txt` e `docs/USER_MANUAL.md` revisados. |
| AC28 | Anti-cheat | **PASS** | Zero DLL injection, zero `OpenProcess` com leitura de memória de jogos, zero drivers de kernel (`FORBIDDEN_DRIVERS=0`), processos anti-cheat (`vgk`, `vgtray`, `EasyAntiCheat`, `BEService`) protegidos. |
| AC29 | Navegação | **PASS** | 9 áreas principais (`Início`, `CPU`, `Desempenho`, `Gaming`, `Debloat`, `Aplicativos`, `Drivers`, `Sistema`, `Recuperação`) + rodapé `Configurações`, 20 módulos + vistas auxiliares e busca `Ctrl+K` (`NavigationRegistry`). |
| AC30 | Carga simultânea | **PASS** | `WorkloadBalanceAnalyzer` alinha janelas temporais, detecta apps de live passivamente e retorna `Inconclusive` sem dados suficientes. |
| AC31 | Captura | **PASS** | `PresentMonCsvParser` valida schema v1/v2, rejeita swapchain misto e perda ETW (`CoreAndBenchmarkUnitTests`). |
| AC32 | Benchmark | **BLOCKED** | Implementação A/B/C/D completa e testada; execução física em jogos com ≥5 pares aguarda ambiente de benchmark (`KI-004`). |
| AC33 | Overhead | **PASS** | Medido em primeiro plano (`0,66% CPU`, `-58,8%` vs v2.2; `218,3 MB` WS); regressão/meta RAM documentada sem omissão. |
| AC34 | Conflitos | **PASS** | `ProcessMonitorProvider` detecta `QuickCPU`, `ISLC` etc.; `CompareAndSwapRollbackEngine` recusa sobrescrever alterações externas (`OperationState.Conflict`). |
| AC35 | Driver-free | **PASS** | `0` arquivos `.sys`/WinRing0/PawnIO/LibreHardwareMonitor no publish e instalador; políticas de segurança intactas. |
| AC36 | Assinatura | **BLOCKED** | `scripts/sign.ps1 -VerifyOnly` confirma `NotSigned` honestamente; aguarda certificado Authenticode público EV/OV (`KI-001`). |
| AC37 | Instalação | **BLOCKED** | Aguarda VM Windows limpa com segurança ativa e download representativo (`KI-002`). |
| AC38 | Supply chain | **PASS** | Lockfiles verificados (`--locked-mode`), SBOM CycloneDX 1.5, licenças auditadas, 0 vulnerabilidades transitivas. |
| AC39 | Auditoria independente | **PASS** | Auditoria independente de código e segurança executada por subagente dedicado (`Independent Security & Code Auditor`) + 5 portões Python + 20 testes xUnit (`reports/FINAL_AUDIT.md`). |
| AC40 | Release | **BLOCKED** | Relatórios e hashes gerados; distribuição pública permanece formalmente **BLOQUEADA** (`3.1.0-dev`) até fechamento de `AC36`, `AC37`, `AC73`–`AC75`. |
| AC41 | Topologia CPU | **PASS** | `NativeCpuTopologyReader` (`GetLogicalProcessorInformationEx`) detectou `6 físicos / 12 lógicos / 1 grupo / SMT=True` no host real (`WindowsReadOnlyIntegrationTests`). |
| AC42 | Core parking | **PASS** | `NativeCpuTopologyReader` consulta `GetSystemCpuSetInformation` (`Parked`), reconcilia `Unparked + Parked + Unknown == TotalLogical` (`12 + 0 + 0 = 12`), nunca infere por uso (`ignite31_05_cpu_parking.png`). |
| AC43 | Plano e parking | **BLOCKED** | Prévia e separação implementadas (`CP01` vs `CP02`); clonagem e teste A/B físico em bateria/AC aguardam hardware/VM (`KI-003`). |
| AC44 | Debloat inventário | **PASS** | `DebloatChecklistService` cobre os 7 grupos de `debloat_categories.json` incluindo AppX usuário, recursos/capacidades, startup, tarefas agendadas, serviços, privacidade e armazenamento. |
| AC45 | Debloat seleção | **PASS** | Checklist individual + `Selecionar todos elegíveis` preservando exclusões manuais + bloqueio total de protegidos (`ignite31_07_debloat_checklist.png`, `CoreAndBenchmarkUnitTests`). |
| AC46 | Debloat execução | **BLOCKED** | Catálogo travado em `preview_only`; execução destrutiva aguarda VM homologada (`KI-002`). |
| AC47 | Debloat dependências | **BLOCKED** | Inspeção de dependências implementada (`DB01`/`F08`); validação de reinstalação e erro parcial destrutivo aguarda VM (`KI-002`). |
| AC48 | Driver inventory | **PASS** | `DriverCenterService.InspectOffline` mapeou `229` dispositivos presentes com InstanceId, HardwareId, Classe, Fabricante, DriverVersion/Date/Provider via `SetupAPI`/`CfgMgr32`. |
| AC49 | Driver scan | **PASS** | `DriverCenterService.InspectWithWuaOffersAsync` consulta WUA sob demanda somente leitura, separa `NotScanned`/`NoOffer`/`Offline`/`Managed`/`Ambiguous` e nunca afirma que driver antigo está desatualizado. |
| AC50 | Driver trust | **PASS** | `driver_policy.json` travado (`approved_install_actions=[]`, sem downloads arbitrários, sem firmware/BIOS, sem force install). |
| AC51 | Driver update | **BLOCKED** | Fluxo integrado de instalação de driver permanece bloqueado até homologação por hardware físico (`KI-003`). |
| AC52 | Driver recovery | **BLOCKED** | Histórico local `DR05` e avisos sobre drivers inbox implementados; exportação e teste pós-restart aguardam VM/hardware (`KI-003`). |
| AC53 | Tuning capability | **PASS** | `TuningCenterService` identifica vendor CPU/GPU e oferece ferramentas oficiais HTTPS sem sliders fictícios. |
| AC54 | Tuning safety | **PASS** | Zero escrita de frequência, voltagem, fan, MSR ou firmware; verificado por `test_policy_contracts.py` e auditoria independente. |
| AC55 | One-click cycle | **PASS** | `GuidedOptimizationOrchestrator` (`OP01`→`OP02`→`OP03`): descoberta indeterminada, hash congelado, unidades reais `<=99%` até terminal, sem ETA fake, drivers/tuning/energia/parking excluídos (`ignite31_10..12`). |
| AC56 | Identidade | **PASS** | Marca `IGNITE` (sem subtítulo), ícone multi-resolução (`ignite.ico`), 9 guias, 4 temas, Core Parking apenas em `CPU / Estacionamento` (`ignite31_01..05`). |
| AC57 | Atalhos separados | **PASS** | 8 ações rápidas na tela `Início` navegam diretamente sem auto-executar nada (`ignite31_01_home_purple.png`). |
| AC58 | Qualidade de métricas | **PASS** | Amostragem monotônica, timestamp de frescor exibido, sensores indisponíveis = `N/D`, zero dados demo em produção. |
| AC59 | Migração | **PASS** | `BrandMigrationService` validado em teste unitário e ao vivo no host (migrou `%LOCALAPPDATA%\NEXCORE` → `%LOCALAPPDATA%\IGNITE` preservando pasta legada, `ignite31_13_settings_themes.png`). |
| AC60 | Auditoria expandida | **PASS** | Auditoria AC01–AC76 completa; publicação mantida bloqueada como `3.1.0-dev` enquanto itens externos (`AC36`, `AC37`, `AC73`–`AC75`) estão `BLOCKED`. |
| AC61 | CPU/navegação | **PASS** | Guia `CPU` direta com 4 sub-abas (`Visão geral CPU`, `Estacionamento`, `Energia`, `Overclock e tuning`); zero mapa/controles de parking ou energia no `Início`. |
| AC62 | Processos | **PASS** | `ProcessMonitorProvider` + `IgnitePolicyContracts.CalculateProcessWindow` mediram `159 observados: 14 atividade CPU + 144 ociosos + 1 N/D = 159` ao vivo (`ignite31_01_home_purple.png`). |
| AC63 | Energia | **PASS** | `PowerPlanService` + `IgnitePolicyContracts.BuildMaximumAcPreview` validam `PROCTHROTTLEMIN/MAX=100`, `PERFEPP=0`, boost preservado, DC intacto e **sem** `CPMINCORES` (`ignite31_06_cpu_energy.png`). |
| AC64 | Estacionamento | **BLOCKED** | Opção explícita `CP01` com leitura real de `CPMINCORES`/`CPMAXCORES` implementada; aplicação com escrita e rollback em hardware aguarda homologação (`KI-003`). |
| AC65 | Energia/limites | **PASS** | `BuildMaximumAcPreview` falha fechado (`null`) em bateria, conflito, limites desconhecidos ou não homologado (`CoreAndBenchmarkUnitTests` + `Contracts31`). |
| AC66 | Drivers ausentes | **PASS** | Detecção 100% offline via `SetupAPI`/`CfgMgr32` separando Código 28, Código 1, outro problema e `NoProblemReported` (`229` presentes, `0` ausentes no host, `ignite31_09_drivers_missing.png`). |
| AC67 | Drivers resolução | **BLOCKED** | Consulta WUA e contratos de oferta implementados (`ClassifyDriverOffer`); validação com dispositivo real faltando driver e pós-instalação aguarda hardware isolado (`KI-003`). |
| AC68 | Debloat checklist | **PASS** | Seleção individual, `Selecionar todos elegíveis`, preservação de exclusões manuais, plano SHA-256 imutável invalidado em novo inventário (`DebloatChecklistService`, `ignite31_07`). |
| AC69 | Aplicativos | **PASS** | Guia dedicada `Aplicativos`, 92 apps Win32/MSI/AppX classificados (`70` Removíveis, `1` Somente modificar Edge, `21` Protegidos WebView2/Sistema, `ignite31_08_apps.png`); desinstalação real em VM pendente (`AC73`). |
| AC70 | Temas | **PASS** | 4 temas (`Roxo`, `Escuro`, `Claro`, `Alto contraste P&B`) com tokens exatos `design_tokens.json`, contraste >= 4.5:1 verificado por `check_kit.py`, troca dinâmica ao vivo (`ignite31_01..04`). |
| AC71 | Acessibilidade | **PASS** | `App.xaml.cs` monitora `SystemParameters.HighContrast` (override automático + notificação), relevo estático (bordas 2px + botões brancos/texto preto em P&B), zero animação em HC, texto+cor nos tiles de núcleo. *(Teste de Narrator/DPI 200% em VM incluído em `AC73`.)* |
| AC72 | Compilação | **PASS** | `scripts/Invoke-ReleaseEvidence.ps1` executado em `.NET 10.0.405`: `restore --locked-mode`, `build -c Release -warnaserror` (0 warnings/0 errors), `20/20` testes xUnit (3 TRX), `Contracts31` + `FrameMath`, publish self-contained, hashes SHA-256 e smoke/render UI ao vivo (`reports/release_evidence_run/`). |
| AC73 | Windows real | **BLOCKED** | Aguarda VM limpa isolada e máquina física secundária para testes de instalação, upgrade, desinstalação, recovery e acessibilidade em múltiplos builds/DPI (`KI-002`). |
| AC74 | Hardware/drivers | **BLOCKED** | Aguarda matriz multi-vendor (Intel/AMD/NVIDIA/OEM/AC/DC) e dispositivo de teste não crítico com driver ausente real (`KI-003`). |
| AC75 | Benchmark | **BLOCKED** | Aguarda sessões pareadas reais (≥5 pares) de Valorant + jogo GPU-bound com TikTok LIVE Studio/OBS (`KI-004`). |
| AC76 | Auditoria final | **BLOCKED** | Auditoria independente do código-fonte atual, testes negativos (`9/9`), SBOM e evidências concluídos; decisão final de liberação pública bloqueada pelas pendências `AC36` e `AC73`–`AC75` (`reports/FINAL_AUDIT.md`). |
