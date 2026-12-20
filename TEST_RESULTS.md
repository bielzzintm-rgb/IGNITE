# TEST_RESULTS.md — IGNITE 3.1

**Última execução verificada:** 2026-12-18 (pós-remediação integral da auditoria independente)  
**SDK:** `.NET 10.0.405` | **OS:** Windows 11 Pro Build `26300` x64

## 1. Script Oficial de Evidências (`scripts/Invoke-ReleaseEvidence.ps1`)
- **Artefatos gerados em:** `reports/release_evidence_run/` (`run.log`, `sdk.log`, `reference-contracts.log`, `reference-frames.log`, `restore.log`, `build.log`, `tests.log`, `windows.json`, `commit.txt`, `status.txt`, `trx/*.trx`).
- **`dotnet restore Nexcore.sln --locked-mode`**: **PASS** (11/11 projetos)
- **`dotnet build Nexcore.sln -c Release --no-restore -warnaserror`**: **PASS** (**0 Avisos, 0 Erros**)
- **`dotnet test --filter Category=ReadOnly --logger trx`**: **PASS — 20/20 testes aprovados (`0` falhas, `0` ignorados)**
  - `Nexcore.Tests.Unit`: **12/12 PASS** (FrameMath, NavigationRegistry 9 áreas/28 telas, IgnitePolicyContracts 3.1, BrandMigrationService, SystemHealthScore, CatalogLoader, ExecutionPlanner, SafetyPolicy PII, CompareAndSwapRollback, WorkloadBalance, PresentMonCsvParser)
  - `Nexcore.Tests.Integration`: **5/5 PASS** (SystemInventory+Hardware driver-free, WindowsReadOnlyInventories, BrokerPipeServer ACL NamedPipe, GuidedOptimizationOrchestrator OP01→OP02→OP03, NativeCpuTopologyReader+PowerPlan+DriverCenterOffline+Tuning+Debloat)
  - `Nexcore.Tests.Security`: **3/3 PASS** (BrokerValidator 9 ataques adversariais, StorageCleanup anti-traversal/anti-TOCTOU, AppUninstallReview WebView2/Edge ModifyOnly)

## 2. Validadores e Referências do Kit IGNITE 3.1
- `python validation/check_kit.py`: **PASS** (`37` telas + `1` atlas, `53` caminhos, `48` ações, `76` AC, `98` fontes, `20` módulos, `8` prompts)
- `python validation/test_frame_math.py`: **PASS** (`7/7 OK`)
- `python validation/test_policy_contracts.py`: **PASS** (`12/12 OK`)
- `python validation/test_contracts31.py`: **PASS** (`19/19 OK`)
- `python validation/test_negative_gates.py`: **PASS** (`9/9 PASS`)
- `reference/FrameMath/FrameMath.csproj`: **PASS**
- `reference/Contracts31/Contracts31.csproj`: **PASS** (`16/16` asserções + snapshot de processos ao vivo)

## 3. Segurança de Dependências e Binários Publicados
- `dotnet package list --project Nexcore.sln --include-transitive --vulnerable`: **PASS — 0 vulnerabilidades** nos 11 projetos.
- Varredura de drivers em `artifacts/publish/win-x64/`: **`FORBIDDEN_DRIVERS=0`** (zero `.sys`, `WinRing0`, `PawnIO`, `LibreHardwareMonitor`).
- `Ignite.AdminBroker.exe --self-check`: **PASS** (`IGNITE AdminBroker v3.1.0 | Protocol=1 | AllowlistedOps=4 | Mode=TypedAllowlistOnly`).
- `IGNITE.exe --smoke-test`: **PASS** (`EXIT=0`).
- `IGNITE.exe --render-audit`: **PASS** (`EXIT=0`, 13 capturas PNG em `reports/screenshots/ignite31_01..13` inspecionadas visualmente, cobrindo os 4 temas e fluxos principais).
- `IGNITE.exe --idle-bench`: **PASS** (`EXIT=0`, `CPU=0,66%`, `WorkingSet=218,3 MB`, `Private=159,8 MB`).
- `scripts/sign.ps1 -VerifyOnly`: **BLOCKED (Exit 1 — esperado para dev-unsigned)**; `-AllowUnsignedDevReport` confirma `Status=NotSigned` para `IGNITE.exe`, `Ignite.AdminBroker.exe` e `IGNITE_Setup_x64.exe` (`AC36`).
