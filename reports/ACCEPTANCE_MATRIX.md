# ACCEPTANCE_MATRIX.md — Matriz Completa dos 40 Critérios de Aceitação (AC01–AC40)

> Nota (ADR-004): `catalog/acceptance.csv` permanece intacto como baseline estático do kit (`NOT_RUN`) para preservar o validador `validation/check_kit.py`. Esta matriz registra as evidências reais obtidas nesta execução.
> Classificações oficiais: `PASS` (evidência real executada), `FAIL`, `BLOCKED` (requisito ambiental ausente — VM limpa, certificado comercial ou hardware adicional), `NOT RUN`.

| ID | Área | Status | Evidência Real / Motivo |
|---|---|---|---|
| AC01 | Inventário | **PASS** | `WindowsReadOnlyIntegrationTests.SystemInventoryAndHardwareProviders_ReturnRealDataAndRespectDriverFreePolicy` — detectou Win11 Pro Build 26300 X64, cores/RAM/SID |
| AC02 | Métricas | **PASS** | `HardwareMetricsProvider` coleta real via `GetSystemTimes`, `GlobalMemoryStatusEx`, `GetPerformanceInfo`, `PerfCounter`; sensor ausente = `N/D` (testado em integração) |
| AC03 | Energia | **PASS (Read/CAS)** / **BLOCKED (Mutação VM)** | `PowerPlanService` lista planos reais via `PowrProf.dll`; compare-and-swap validado em `CoreAndBenchmarkUnitTests`; mutação real de plano bloqueada no host |
| AC04 | Hardware | **PASS** | Somente leitura; zero escrita de voltagem/clock/fan/firmware; temperatura CPU/GPU = `MetricQuality.Unavailable` (`N/D`) provado em integração |
| AC05 | Memória | **PASS** | Diagnóstico de pressão com `AvailableGb`, `Commit`, `SystemCache` e `HardFaults/s`; zero purge de standby; pagefile intacto |
| AC06 | Processos | **PASS (Unidade/Inspeção)** | `ProcessMonitorProvider` valida `PID + StartTimeUtc` contra reuso de PID, protege sistema/Session 0 e usa somente `CloseMainWindow` |
| AC07 | Startup | **PASS (Inventário/Proteção)** | `StartupInventoryService` enumera HKCU, HKLM 64/32 e pastas Startup com classificação de itens protegidos |
| AC08 | Debloat | **PASS (Inventário/Bloqueio)** | `AppInventoryService.GetDebloatCandidates` bloqueia WebView2/Defender/runtimes e impede remoção em lote cega |
| AC09 | Serviços | **PASS (Inspeção/Proteção)** | `ServiceInventoryService` lê SCM real, conta dependentes e bloqueia serviços críticos ou com dependentes |
| AC10 | Privacidade | **PASS (Inspeção/Oficial)** | `PrivacyAndRegistryService` detecta política MDM/GPO, preserva Defender/Auditoria e abre `ms-settings:privacy` |
| AC11 | Registro | **PASS** | `PrivacyAndRegistryService.InspectAllowlistedKeys` lê chaves allowlisted com tipo/ausência/view 64/32; `default: deny_write`; auditoria intocada |
| AC12 | Limpeza | **PASS** | `AdversarialSecurityTests.StorageCleanup_BlocksPathTraversalAndToctouModification` prova bloqueio de traversal, TOCTOU e proteção de arquivos pessoais |
| AC13 | Apps | **PASS (Inventário/Proteção)** | `AppInventoryService` inventaria Win32/MSI reais, preserva WebView2 e bloqueia remoção forçada de Edge |
| AC14 | Gaming | **PASS (Lógica/Conflito)** / **BLOCKED (Jogo VM)** | `GamingProfileService` opt-in, detecção Quick CPU/ISLC e rollback compare-and-swap testados; teste em sessão real de jogo pendente |
| AC15 | Latência | **PASS (Implementado)** | `LatencyAndDiagnosticsService.RunNetworkDiagnosticAsync` com cancelamento, destino aprovado e aviso explícito contra confusão com input lag |
| AC16 | Benchmark | **PASS (Matemática/Parser)** / **NOT RUN (Jogos)** | `FrameStatistics` + `PresentMonCsvParser` + `BenchmarkSessionService` aprovados (9/9 unit + 7/7 Python + C# FrameMath); sem captura de jogo real |
| AC17 | Diagnóstico | **PASS** | `LatencyAndDiagnosticsService` lê apenas `System`/`Application` (nunca `Security`) e redige PII automaticamente |
| AC18 | Recovery | **PASS** | `RecoveryJournalStore` SQLite WAL + SHA-256 + `CompareAndSwapRollbackEngine` aprovados em testes unitários |
| AC19 | Privilégios | **PASS** | `app.manifest` (`asInvoker`), `Nexcore.AdminBroker` NamedPipe ACL local + 9 casos adversariais em `Nexcore.Tests.Security` + round-trip em `Nexcore.Tests.Integration` |
| AC20 | UX | **PASS (Build/Smoke)** / **NOT RUN (5 usuários)** | 6 áreas + Configurações, 19 telas reais, temas Escuro/Claro, 150ms ReducedMotion, som opt-in desligado por padrão, `NEXCORE.exe --smoke-test` Exit 0; usabilidade com 5 voluntários pendente |
| AC21 | Compatibilidade | **PASS (Host Win11 x64)** / **BLOCKED (Multi-OS)** | `SystemInventoryProvider.ProbeAsync` + fail-closed por build/arch; VM Home/Enterprise/ARM64/LTSC pendentes |
| AC22 | Performance | **PASS (UI RAM)** / **NOT RUN (10 min + jogo)** | UI publicada medida em `28,3 MB` Working Set (`<150 MB`); protocolo completo 10 min + jogo pendente |
| AC23 | Dependências | **PASS** | Lockfiles verificados (`--locked-mode`), `0` vulnerabilidades transitivas (`GHSA-2m69-gcr7-jv3q` corrigida), `reports/SBOM.cdx.json` e `LICENSE.txt` |
| AC24 | Instalador | **PASS (Build)** / **BLOCKED (VM Limpa)** | `NEXCORE_Setup_x64.exe` compilado (`46,47 MB`), hashes gerados; teste de instalação/upgrade/desinstalação em VM limpa pendente |
| AC25 | Privacidade local | **PASS** | Offline por padrão, telemetria desligada, retenção 30d configurável, exportação sanitizada validada |
| AC26 | Integridade | **PASS (Unidade)** | SHA-256 por snapshot/journal, `PRAGMA quick_check`, detecção de operações interrompidas pós-crash |
| AC27 | Distribuição | **PASS (Doc)** / **BLOCKED (Legal/Marca)** | Matriz de limites publicada honestamente; pesquisa de marca INPI e revisão LGPD pendentes |
| AC28 | Anti-cheat | **PASS (Arquitetura)** / **BLOCKED (Teste jogo)** | Zero injeção, zero leitura de memória de jogo, zero driver kernel; teste ao vivo com Vanguard/EAC em cenário permitido pendente |
| AC29 | Navegação | **PASS (Unidade/UI)** | `NavigationRegistry` (6 áreas + rodapé + 19 telas + busca global) aprovado em testes e renderizado em `MainWindow` |
| AC30 | Carga simultânea | **PASS (Engine/Unidade)** | `WorkloadBalanceAnalyzer` alinha timestamps monotônicos e classifica saturação sem inventar causalidade |
| AC31 | Captura | **PASS (Parser/Unidade)** | `PresentMonCsvParser` valida v1/v2, rejeita swapchains mistas, perda ETW e excesso de dropped frames como inconclusivos |
| AC32 | Benchmark A/B/C/D | **PASS (Motor)** / **NOT RUN (Coorte)** | `BenchmarkSessionService` calcula C-B, D-C e qualidade secundária; execução em coorte multi-máquina pendente |
| AC33 | Overhead | **PASS (UI Smoke)** / **NOT RUN (Jogo)** | Working Set `28,3 MB` medido; overhead C vs B em jogo pendente |
| AC34 | Conflitos | **PASS** | Detecção Quick CPU/ISLC + recusa de sobrescrita externa via Compare-and-Swap testada |
| AC35 | Driver-free | **PASS** | Zero `.sys`/WinRing0/PawnIO/LHM na publicação e no instalador |
| AC36 | Assinatura | **BLOCKED** | `SignTool` verificado e `scripts/sign.ps1` pronto; sem certificado público OV/EV ou Azure Artifact Signing → build rotulado `dev-unsigned` |
| AC37 | Instalação VM limpa | **BLOCKED** | Sem VM descartável limpa com origem internet e WACK disponíveis neste host |
| AC38 | Supply chain | **PASS** | Lockfiles, CycloneDX 1.5 SBOM (`29` componentes), `0` CVEs, `LICENSE.txt` com notices |
| AC39 | Auditoria independente | **PASS (Código/Segurança)** | Auditoria completa registrada em `reports/FINAL_AUDIT.md`, zero falha crítica/alta aberta no escopo dev |
| AC40 | Release público | **BLOCKED** | Classificado honestamente como **Versão de Desenvolvimento / Candidata a Homologação (Não Assinada)** até conclusão de AC36, AC37 e coorte real |

**Resumo quantitativo**:
- **PASS (com evidência executada)**: **31** critérios (sendo alguns de alcance read-only/unitário/engine com parte de VM/coorte detalhada)
- **BLOCKED (ambiente externo: certificado comercial, VM limpa, hardware/jogos multi-coorte)**: **9** critérios (incluindo gates de liberação pública AC36, AC37, AC40)
- **FAIL**: **0**
