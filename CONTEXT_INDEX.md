# CONTEXT_INDEX.md — Mapa Mestre do Repositório IGNITE 3.1

Use este índice para localizar requisitos, módulos e evidências sem reler todo o repositório.

## 1. Regras e Governança
- `AGENTS.md` / `MASTER_PROMPT_IGNITE.md` / `LEIA-ME.md`: regras permanentes, invariantes de segurança, identidade IGNITE 3.1, 9 áreas + rodapé, 4 temas, driver-free e entrega autocontida.
- `.agents/skills/ignite-audit/SKILL.md`: checklist de auditoria IGNITE 3.1.
- `.agents/skills/context-governor/SKILL.md`: governança de contexto e economia de tokens.

## 2. Especificação Oficial (`docs/01`–`docs/33`)
- `docs/01`–`docs/20`: núcleo produto, arquitetura, segurança, registro, compatibilidade, design, benchmark, release, plano de testes, aceite, fontes, auditoria, mapa de telas, workload, assinatura, gate de dependências, scorecard e gate de entrega.
- `docs/21_BRAND_MIGRATION.md`: migração `NEXCORE` → `IGNITE`, preservação de dados e namespace interno.
- `docs/22_CPU_PERFORMANCE.md` & `docs/28_CPU_POWER_PROFILES.md`: topologia CPU (`GetLogicalProcessorInformationEx`), estacionamento (`GetSystemCpuSetInformation` exclusivo em `CP01`) e perfis de energia (`CP02` Máximo desempenho CA sem parking).
- `docs/23_DEBLOAT_GRANULAR.md` & `docs/30_DEBLOAT_CHECKLIST_APPS.md`: checklist granular 7 grupos, seleção preservando exclusões manuais, recursos/tarefas (`DB01`) e desinstalação oficial de apps (`F12`/`AP01` + Edge/WebView2).
- `docs/24_DRIVERS.md` & `docs/29_DRIVER_MISSING.md`: `SetupAPI`/`CfgMgr32` offline (Código 28 vs 1 vs problema) + consulta sob demanda somente leitura WUA (`F19`/`DR02`–`DR05`).
- `docs/25_TUNING_CENTER.md`: central somente leitura (`F20`) + ferramentas oficiais do fabricante.
- `docs/26_OPTIMIZATION_FLOW.md`: fluxo `OP01`→`OP02`→`OP03`, progresso por unidades reais, sem ETA fake, sem drivers/tuning/energia/parking/R2.
- `docs/31_THEMES.md`: 4 temas (`purple`, `dark`, `light`, `contrast` P&B) + override `SystemParameters.HighContrast`.
- `docs/32_AUDIT_DELTA.md` & `docs/33_RELEASE_CLOSURE.md`: fechamento técnico `AC72`–`AC76` e `scripts/Invoke-ReleaseEvidence.ps1`.

## 3. Catálogos, Referências e Validadores
- `catalog/` (15 arquivos): `navigation.json` (9 áreas + rodapé, 20 módulos), `actions.json` (48 ações), `design_tokens.json` (4 temas), `power_profiles.json`, `driver_policy.json`, `debloat_categories.json`, `app_removal_policy.json`, `flow_contract.json`, `registry_policy.json`, `visual_manifest.json` (37 pranchas + atlas), `acceptance.csv` (76 ACs), `release_closure.csv` (`AC72`–`AC76`), `sources.json` (98 fontes).
- `reference/FrameMath/` e `reference/Contracts31/`: projetos C# de referência determinísticos.
- `validation/`: `check_kit.py`, `test_frame_math.py`, `test_policy_contracts.py`, `test_contracts31.py`, `test_negative_gates.py`.

## 4. Arquitetura da Solução Real (`Nexcore.sln`)
- `src/Nexcore.Core`: contratos (`Ignite31Contracts`, `CoreContracts`), `BrandMigrationService`, `NavigationRegistry` (9 áreas/28 telas), `UserSettings` (4 temas), `FrameStatistics`, `ExecutionPlanner`, `SafetyPolicy`.
- `src/Nexcore.Recovery`: `RecoveryJournalStore` (SQLite WAL + SHA-256) e `CompareAndSwapRollbackEngine`.
- `src/Nexcore.Hardware`: `SystemInventoryProvider`, `HardwareMetricsProvider`, `NativePdhGpuReader`, `NativeCpuTopologyReader`.
- `src/Nexcore.Monitor`: `ProcessMonitorProvider` (passagem única + `ProcessWindowCounts` monotônico), `AdaptiveMonitorService`, `WorkloadBalanceAnalyzer`.
- `src/Nexcore.Windows`: `PowerPlanService`, `TuningCenterService`, `DriverCenterService`, `DebloatChecklistService`, `AppInventoryService`, `GuidedOptimizationOrchestrator`, `StartupInventoryService`, `ServiceInventoryService`, `PrivacyAndRegistryService`, `StorageCleanupService`, `GamingProfileService`, `LatencyAndDiagnosticsService`.
- `src/Nexcore.Benchmark`: `PresentMonCsvParser` e `BenchmarkSessionService`.
- `src/Nexcore.AdminBroker` (`Ignite.AdminBroker.exe`): NamedPipe com ACL local, allowlist tipada, sem shell.
- `src/Nexcore.Desktop` (`IGNITE.exe`): WPF/MVVM, 4 temas dinâmicos (`Themes/*.xaml`), `Assets/ignite.ico` (7 resoluções), busca `Ctrl+K`, overlays `OP01`–`OP03`.
- `tests/`: `Nexcore.Tests.Unit` (12), `Nexcore.Tests.Integration` (5), `Nexcore.Tests.Security` (3) — todos com `[Trait("Category", "ReadOnly")]`.
- `installer/IGNITE.iss` & `scripts/sign.ps1`: instalador Inno Setup 6 (`IGNITE_Setup_x64.exe`) e pipeline Authenticode SignTool.

## 5. Relatórios e Evidências (`reports/`)
- `reports/release_evidence_run/`: saída real de `scripts/Invoke-ReleaseEvidence.ps1` (logs + 3 `.trx`).
- `reports/ACCEPTANCE_MATRIX_76.md`, `reports/FINAL_AUDIT.md`, `reports/SCORECARD.md`, `reports/PERFORMANCE_REPORT.md`, `reports/SBOM.cdx.json`, `reports/SHA256SUMS_ARTIFACTS.txt`, `reports/screenshots/ignite31_01..13.png`.
