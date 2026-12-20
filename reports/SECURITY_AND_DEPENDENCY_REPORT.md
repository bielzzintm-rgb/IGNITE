# SECURITY_AND_DEPENDENCY_REPORT.md — Auditoria de Segurança e Dependências

- **Data (UTC)**: 2026-12-17
- **Política aplicada**: `AGENTS.md`, `docs/03_SAFETY.md`, `docs/04_REGISTRY.md`, `docs/16_SIGNING.md`, `docs/18_DEPENDENCY_GATE.md`

## 1. Verificação de Invariantes de Segurança

| Invariante | Estado | Evidência |
|---|---|---|
| Zero drivers de kernel adicionais (sem WinRing0, PawnIO, LibreHardwareMonitor) | **PASS** | Varredura em `artifacts/publish/win-x64`: `0` arquivos `.sys`, `0` referências a WinRing0/PawnIO/LHM |
| UI não elevada (`asInvoker`) | **PASS** | `src/Nexcore.Desktop/app.manifest`: `<requestedExecutionLevel level="asInvoker" uiAccess="false" />` |
| Broker mínimo separado sem shell arbitrário | **PASS** | `Nexcore.AdminBroker.exe`: allowlist fechada (4 IDs tipados), NamedPipe ACL restrito ao SID atual, limite 32 KiB, nonce anti-replay, janela temporal 60s |
| Testes adversariais IPC (oversize, malformed JSON, shell injection, SID spoof, expired, traversal, replay) | **PASS** | `Nexcore.Tests.Security` (`2/2 PASS`) + `Nexcore.Tests.Integration` (round-trip NamedPipe real `PASS`) |
| Proteção anti-reparse / anti-traversal / anti-TOCTOU na limpeza de armazenamento | **PASS** | `StorageCleanupService` + `AdversarialSecurityTests.StorageCleanup_BlocksPathTraversalAndToctouModification` (`PASS`) |
| Preservação de Defender, Firewall, UAC, Windows Update, Auditoria, WebView2, Anti-cheat | **PASS** | `SafetyPolicy` + `CoreAndBenchmarkUnitTests.SafetyPolicy_ProtectsCriticalAssetsAndRedactsPii` (`PASS`) |
| Catálogo deny-by-default sem payloads executáveis | **PASS** | `catalog/actions.json` (todas `approved: false`, `automatic: false`), `catalog/registry_policy.json` (`default: deny_write`, `approved_write_keys: []`), `CatalogLoader` rejeita chaves de comando |
| Redação de PII em relatórios diagnósticos locais | **PASS** | `SafetyPolicy.RedactSensitiveText` remove usuário, hostname, SID e IPv4 (testado em unidade) |
| Assinatura Authenticode pública | **BLOCKED** | `scripts/sign.ps1 -VerifyOnly`: `NotSigned` (ausência de certificado OV/EV ou Azure Artifact Signing comercial); nenhum certificado fictício ou contorno de SmartScreen foi usado |

## 2. Auditoria de Dependências e Supply Chain (`reports/SBOM.cdx.json`)

- **Comando executado**: `dotnet package list --project Nexcore.sln --include-transitive --vulnerable --format json`
- **Resultado**: **0 vulnerabilidades conhecidas** (diretas ou transitivas) em todos os 11 projetos após mitigação de `GHSA-2m69-gcr7-jv3q` (fixação explícita de `SQLitePCLRaw.lib.e_sqlite3 2.1.14`).
- **Lockfiles**: `packages.lock.json` gerado para todos os projetos; `dotnet restore --locked-mode` aprovado (`Exit 0`).
- **SBOM**: `reports/SBOM.cdx.json` (formato CycloneDX 1.5, `29` componentes catalogados, separando `required` de produção e `optional` de teste).

### Dependências Diretas de Produção
| Pacote | Versão | Licença SPDX | Uso |
|---|---|---|---|
| `CommunityToolkit.Mvvm` | `8.4.0` | MIT | MVVM / RelayCommand / ObservableProperty |
| `Microsoft.Extensions.DependencyInjection` | `10.0.0` | MIT | Composição de serviços |
| `Microsoft.Data.Sqlite` | `10.0.0` | MIT | Journal WAL persistente (`Nexcore.Recovery`) |
| `SQLitePCLRaw.lib.e_sqlite3` | `2.1.14` | Apache-2.0 / Public Domain | Biblioteca nativa SQLite3 corrigida (`GHSA-2m69-gcr7-jv3q`) |
| `System.Management` | `10.0.0` | MIT | Inventário CIM/WMI sob demanda (cacheado) |
| `System.ServiceProcess.ServiceController` | `10.0.0` | MIT | Inventário read-only do SCM |
| `System.Diagnostics.PerformanceCounter` | `10.0.0` | MIT | Contadores nativos Windows (RAM, CPU, GPU Engine/VRAM) |
| `System.Diagnostics.EventLog` | `10.0.0` | MIT | Eventos operacionais (`System`/`Application`; nunca `Security`) |
