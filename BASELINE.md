# IGNITE 4.0 — BASELINE TÉCNICO (ETAPA ZERO)

- **Workspace**: `d:\Antigravity Projetos\NEXCORE`
- **Commit base preservado**: `90c38a3` (branch de backup `backup/ignite-3.1-pre-4.0`, tag `v3.1.0-ignite-dev`)
- **Host de auditoria**: Windows 11 Pro Build `26300` x64 | AMD Ryzen 5 2600 (6C/12T) | AMD Radeon RX 6650 XT (8 GB VRAM) | 23,95 GB RAM
- **Toolchain verificada**: `.NET SDK 10.0.405` | `Inno Setup 6.7.3` | `SignTool 10.0.26100.0` | `Python 3.x` | `Git`
- **Kit 4.0 importado e validado estaticamente**:
  - `python validation/check_kit.py`: `PASS 110 AC, 59 actions, 126 sources, 25 modules, 9 areas + settings, 21 mockups + atlas. Static only.`
  - `python validation/test_contracts_v4.py`: `34/34 OK` (0,034s)
  - `python validation/test_negative_gates.py`: `PASS: 9 tamper cases rejected`

---

## 1. Inventário Real da Solução `Nexcore.sln` (Baseline 3.1)

| Projeto | Camada | Estado 3.1 | Papéis na Evolução 4.0 |
|---|---|---|---|
| `src/Nexcore.Core` | Contratos, Catálogo, Navegação, Settings, Math, Migração | Compila Release 0 warnings; 20 módulos (`F01`–`F20`), `BrandMigrationService` usa `File.Copy` bruto no SQLite | Adicionar `Ignite40Contracts.cs` (port completo de `contracts_v4.py`), `ActionLifecycleState`, 25 módulos (`F01`–`F25`), settings 4.0 (agente/bandeja/startup/HUD/updater), migração SQLite Online Backup API |
| `src/Nexcore.Recovery` | SQLite WAL Journal, Snapshots, CAS Rollback | Funcional para `snapshots` e `journal_entries`, sem tabela `action_ledger` e sem `SqliteConnection.BackupDatabase` | Adicionar `action_ledger`, detecção de drift (`Persisted`/`Drifted`), CAS rollback persistido e método `BackupDatabaseTo` usando SQLite Online Backup API |
| `src/Nexcore.Hardware` | Win32 CPU Topology/Parking, DXGI/PDH GPU, Memória, Processos | 100% driver-free; sem sensores de temperatura/clock de GPU via DLL oficial do fabricante | Adicionar `VendorSensorProbe.cs` (leitura segura de `amdadlx64.dll`/`atiadlxx.dll`/`nvml.dll`/`ControlLib` do System32 sem drivers de kernel e sem binários não licenciados) |
| `src/Nexcore.Monitor` | `AdaptiveMonitorService`, `WorkloadBalanceAnalyzer` | Loop adaptativo 2s/10s; consumo idle medido na 3.1: `0,66%` CPU / `218,3 MB` WS / `159,8 MB` Private | Otimizar alocações e cadência, compartilhar ring buffers de 60s para `F01`/`F21`/`F22`/Header mini-telemetria, suportar pausa real pelo agente de bandeja |
| `src/Nexcore.Benchmark` | `PresentMonCsvParser`, `BenchmarkSessionService` | Parser CSV e estatísticas A/B determinísticas; sem captura ao vivo PresentMon/ETW | Adicionar `PresentMonLiveCaptureService.cs` (captura externa sem injeção de DLL, `PID+StartTime`, presented vs displayed, flag `N < 1000` preliminar) |
| `src/Nexcore.Windows` | 12 serviços Windows (`PowerPlan`, `DriverCenter`, `Debloat`, `AppInventory`, `Startup`, `Services`, `Storage`, `PrivacyRegistry`, `Tuning`, `Gaming`, `Latency`, `GuidedOrchestrator`) | Maioria somente leitura / prévia / handoff externo (`OpenInfoModal`, `ms-settings:windowsupdate`, URLs de fabricante) | Implementar handlers reais tipados + readback independente + CAS rollback em `PowerPlanService`, `StartupInventoryService`, `AppInventoryService`, `WorkloadRulesService`, `DriverCenterService` (WUA Download/Install individual), `SessionAgentService` (`F23`), `AdvancedDiagnosticsService` (`F24` ETW/WPR + OBS WebSocket local), `AppUpdaterService` (`F25`) e `ActionExecutionService` |
| `src/Nexcore.AdminBroker` | Helper elevado tipado via Named Pipe (`Ignite.AdminBroker.exe`) | `Program.cs:33-39` retorna `BLOCKED_UNHOMOLOGATED` fixo para toda mutação; apenas 4 ops no allowlist | Expandir `BrokerProtocol` + `BrokerActionDispatcher` para todas as ops tipadas R1/R2 com validação rigorosa, journal-before-write, política de homologação runtime, readback e CAS rollback |
| `src/Nexcore.Desktop` | WPF/MVVM (`IGNITE.exe`), 4 temas, 20 telas, `MainWindow.xaml`, `MainViewModel.cs` | 9 áreas sem agrupamento, sem mini-header, sem splash, sem bandeja/segundo plano, sem HUD externo, `ComboBox` com contraste degradado (`KI-007`), `WS = 218,3 MB` | Evoluir para shell 4.0: 3 grupos laterais + footer com status do agente, mini-telemetria no header, 25 módulos (`F01`–`F25`), `SplashWindow`, `SystemTrayService` (Win32 `Shell_NotifyIconW` sem WinForms), `HudOverlayWindow` transparente click-through, `ComboBox` temático, otimização de RAM/CPU |
| `tests/Nexcore.Tests.*` | Unit (11), Integration (4), Security (5) = 20 testes 3.1 | 20/20 PASS na 3.1 (evidência em `reports/release_evidence_run/test_results.trx`) | Expandir para cobertura completa 4.0 (contratos v4, Action Ledger, SQLite Backup, CAS/Drift, Workload Rules em processo isolado, Startup HKCU isolado, SessionAgent mutex/reapply, F25 Updater adversarial completo, Broker adversarial) |

---

## 2. Notas Baseline (Auditoria Externa da 3.1) e Causas Raiz

| Dimensão | Nota 3.1 | Meta 4.0 | Causas Raiz Verificadas no Código 3.1 |
|---|---|---|---|
| **Execução efetiva das ações** | **3,0 / 10** | **>= 9,0 / 10** | `AdminBroker/Program.cs:33-39` bloqueia 100% das escritas; `MainViewModel.cs:760-793, 834-850, 1829-1920, 2022-2045` abre apenas `OpenInfoModal` ou `Process.Start(URL/ms-settings)`; `PowerPlanService`, `StartupInventoryService`, `AppInventoryService`, `DriverCenterService` não possuem métodos de escrita + readback + CAS rollback; sem `action_ledger`. |
| **Distribuição** | **4,0 / 10** | **>= 9,0 / 10** (ou bloqueio transparente se sem cert/feed) | Sem assinatura Authenticode real (certificado não fornecido), sem feed HTTPS de atualizações (`F25` inexistente na 3.1), sem instalador 4.0 testado em upgrade 3.1→4.0 e limpeza de artefatos de background. |
| **Desempenho** | **6,0 / 10** | **>= 9,0 / 10** | Idle 3.1 = `0,66%` CPU / `218,3 MB` WS / `159,8 MB` Private (acima da meta UI `<= 150 MB` WS e sem agente leve `<= 60 MB` / `<= 0,5%` CPU); sem captura FPS/frametime ao vivo (`F22`) e sem benchmark real em jogos (bloqueio de ambiente de jogos). |
| **Cobertura funcional** | **7,0 / 10** | **>= 9,0 / 10** | Faltam módulos `F21` (Monitoramento), `F22` (FPS/HUD + overlay externo), `F23` (Segundo plano + bandeja + startup + reapply), `F24` (Diagnóstico avançado ETW/WPR + Workload 2.0 + OBS), `F25` (Atualizações in-app assinadas), instalação WUA em `F19` e probe oficial de sensores GPU em `F20`. |
| **Interface e usabilidade** | **7,5 / 10** | **>= 9,0 / 10** | Sem regiões agrupadas na sidebar, sem strip de mini-telemetria no topo, sem splash leve, sem ícone `gamepad-2` em Gaming, `ComboBox` sem estilo nos 4 temas (`KI-007`), sem badges explícitos de ciclo de vida da ação (`Disponível`/`Verificado`/`Persistido`/`Divergente`/`Bloqueado`/`Revertido`). |
| **Arquitetura** | **8,0 / 10** | **>= 9,0 / 10** | `BrandMigrationService.cs:85` usa `File.Copy` direto no SQLite em vez de SQLite Online Backup API; `ActionExecutionService` centralizado ausente; `MainViewModel.cs` concentra muita lógica de ações. |
| **Segurança estrutural** | **8,0 / 10** | **>= 9,0 / 10** | Boa base (0 drivers proibidos, 0 CVEs, pipe com ACL/SID/nonce), porém falta enforcement de `Ignite40Contracts`, proteção anti-TOCTOU/ACL de staging do updater (`F25`), `WinVerifyTrust`, DPAPI para segredo OBS local e testes adversariais das novas superfícies. |

---

## 3. Mapa Resumido UI → Command → Service → Broker → Action (59 Ações do Catálogo 4.0)

- **Leitura/Diagnóstico (`R0` — 27 ações)**: `inventory.system`, `cpu.monitor`, `cpu.topology`, `cpu.parking.read`, `power.plan.list`, `gpu.monitor`, `memory.monitor`, `process.monitor`, `startup.inventory`, `debloat.inventory`, `debloat.features.inventory`, `debloat.tasks.inventory`, `service.inventory`, `privacy.inspect`, `registry.inspect`, `storage.scan`, `apps.inventory`, `gaming.profile.local`, `workload.observe`, `network.latency.test`, `benchmark.import`, `benchmark.compare`, `diagnostics.export`, `drivers.inventory`, `drivers.missing.detect`, `drivers.updates.query`, `drivers.problems.inspect`, `drivers.history.read`, `tuning.monitor`, `monitor.live`, `fps.capture.read`, `diagnostics.etw.capture`, `obs.local.observe`, `update.check` → implementadas nativamente sem elevação, sem mutação e com `N/D` explícito quando sensor/API indisponível.
- **Mutações Reversíveis (`R1` — 16 ações)**: `power.plan.switch`, `power.profile.maximum`, `power.parking.profile`, `startup.thirdparty.preference`, `debloat.thirdparty.task`, `service.optional.thirdparty`, `gaming.rules.apply`, `recovery.rollback`, `settings.local`, `background.agent.toggle`, `background.startup.toggle`, `background.reapply.toggle`, `hud.overlay.toggle`, `hud.hotkey.config`, `update.preferences`, `update.channel.config` → suportadas pelo novo motor `ActionExecutionService` + `RecoveryJournalStore.ActionLedger` + readback + CAS rollback + política de execução explícita (nunca automática).
- **Mutações R2 / Destrutivas / Hardware (`R2` — 13 ações)**: `process.close.graceful`, `storage.temp.confirmed`, `debloat.optional.feature`, `apps.uninstall.official`, `drivers.update.selected`, `drivers.missing.install`, `drivers.export.backup`, `gpu.vendor.tuning.auto`, `app.update.download`, `app.update.install` → revisão individual obrigatória, confirmação explícita, verificação pós-ação, e gate estrito de hardware/assinatura/canal conforme `contracts_v4.py`.
- **Estritamente Bloqueadas / Handoff Oficial (`R0/Blocked` — 3 ações)**: `privacy.settings.open`, `tuning.vendor.handoff`, `cpu.hardware.tuning.blocked` → preservadas sem contorno de segurança (CPU physical OC/undervolt permanece `BLOCKED` sem driver de kernel).
