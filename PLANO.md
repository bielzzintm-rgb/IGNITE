# IGNITE 4.0 — PLANO TÉCNICO E RUBRICA DE AUDITORIA

## 1. Estratégia de Governança de Modelos e Economia de Tokens
- **Curadoria / Planejamento / Especificação / UX / Revisão Visual**: Análise estruturada via catálogo e mockups oficiais (`assets/00_atlas.png`–`21_hud_bandeja.png`), evitando releituras integrais.
- **Implementação Técnica (C# / .NET 10 / Win32 / WPF / Segurança / Testes)**: Execução incremental em 5 fases autocontidas, compilando e validando após cada fase com `-warnaserror`.
- **Auditoria Independente**: Subagente `research` dedicado (`Independent Security & Code Auditor`) com contexto isolado para revisar todos os arquivos novos/alterados da 4.0 antes da liberação final, seguido de correção de achados e regressão completa.

## 2. Fases de Implementação

### Fase 1 — Motor de Execução Real, Contratos 4.0, Action Ledger e AdminBroker (P0)
- `src/Nexcore.Core/Contracts/Ignite40Contracts.cs`: Port 1:1 de `reference/contracts_v4.py` (`CanReapply`, `IsGpuTuningAllowed`, `CanInstallDriver`, `CalculateFramesV4`, `ValidateSemVerStable`, `ValidateUpdateManifest`) + `ActionLifecycleState` + `HomologationPolicyGate`.
- `src/Nexcore.Recovery/RecoveryJournalStore.cs`: Tabela `action_ledger`, detecção de drift (`Persisted`/`Drifted`), CAS rollback persistido e método `BackupDatabaseTo` via `SqliteConnection.BackupDatabase`.
- `src/Nexcore.Core/Migration/BrandMigrationService.cs`: Migrar cópia SQLite para usar Online Backup API (com fallback seguro se DB ausente) e atualizar versão para `IGNITE 4.0`.
- `src/Nexcore.AdminBroker/*`: Expandir allowlist tipada, criar `BrokerActionDispatcher.cs` com validação estrita, execução real tipada (PowrProf, Startup, Temp, WUA, App Uninstall, Workload Rules) + readback + CAS rollback.
- `src/Nexcore.Windows/Services/`: Implementar métodos reais verificados em `PowerPlanService.cs`, `StartupInventoryService.cs`, `AppInventoryService.cs`, `WorkloadRulesService.cs` e orquestrador central `ActionExecutionService.cs`.

### Fase 2 — Segundo Plano (`F23`), Bandeja Win32, Monitoramento (`F21`), FPS/HUD (`F22`), Diagnóstico (`F24`) e Sensores Oficiais (P1)
- `src/Nexcore.Hardware/Native/VendorSensorProbe.cs`: Carregamento seguro somente-leitura de bibliotecas oficiais instaladas no sistema (`amdadlx64.dll` / `atiadlxx.dll`, `nvml.dll`, Intel ControlLib) para temperatura/clock/capacidade GPU (zero kernel driver; fallback `N/D`).
- `src/Nexcore.Windows/Services/SessionAgentService.cs`: Singleton por SID (`Local\IGNITE_SessionAgent_<SID>`), opt-in startup Windows (`HKCU\...\Run` com readback/remoção), Pausa vs Sair, sleep/resume, e `SafeReapplyEngine` (somente lista R1 segura).
- `src/Nexcore.Desktop/Services/SystemTrayService.cs`: Implementação leve via Win32 `Shell_NotifyIconW` (zero dependência WinForms, economizando ~20 MB RAM).
- `src/Nexcore.Benchmark/PresentMonLiveCaptureService.cs`: Adaptador externo PresentMon CLI/ETW sem injeção de DLL, `PID+StartTime`, presented vs displayed, flag `N < 1000`.
- `src/Nexcore.Desktop/HudOverlayWindow.xaml(.cs)`: Janela overlay transparente Always-On-Top click-through (`WS_EX_TRANSPARENT` + `WS_EX_NOACTIVATE`), hotkey global, 4 temas, fallback explícito em fullscreen exclusivo/anti-cheat.
- `src/Nexcore.Windows/Services/AdvancedDiagnosticsService.cs`: Captura limitada sob demanda WPR/ETW cancelável + cliente local read-only OBS WebSocket (`GetStats`) com segredo protegido por DPAPI (`ProtectedData`).

### Fase 3 — Drivers WUA Integrado (`F19`), Tuning Gate (`F20`) e Atualizador Assinado (`F25`) (P1/P2)
- `src/Nexcore.Windows/Services/DriverCenterService.cs`: Adicionar `DownloadAndInstallSelectedOfferAsync` via WUA COM (`IUpdateDownloader` / `IUpdateInstaller`), gated por `Ignite40Contracts.CanInstallDriver`, com EULA, readback PnP, estado `PendingRestart` e agendamento opcional respeitando bateria/rede medida.
- `src/Nexcore.Windows/Services/TuningCenterService.cs`: Integrar `VendorSensorProbe` + matriz de capacidade por GPU + gate R2 `IsGpuTuningAllowed` (CPU OC/UV permanece bloqueado com transparência).
- `src/Nexcore.Windows/Services/AppUpdaterService.cs`: Verificador real de manifesto assinado (Ed25519/RSA + SHA-256 + SemVer + monotonic sequence + HTTPS host allowlist + download pausável/cancelável + `WinVerifyTrust` + staging com ACL do usuário + `BackupDatabaseTo` antes de instalar) + estado `"Canal não configurado"` quando `feed_url == null`.

### Fase 4 — Evolução WPF 4.0, 4 Temas, Animações, Splash e Redução de RAM/CPU (P1)
- `Directory.Build.props` → `4.0.0` / `4.0.0-dev`; `NavigationRegistry.cs` → 25 módulos (`F01`–`F25`), 3 regiões laterais + rodapé, 5 abas Desempenho, 5 abas Gaming, 3 abas Configurações, ícone `gamepad-2`.
- `SplashWindow.xaml(.cs)`: Animação leve do foguete IGNITE (`0,6–1,2s`), pulada em cold start rápido, movimento reduzido, alto contraste ou `--tray`, sem som.
- `MainWindow.xaml` & `Themes/*.xaml`: Mini-header persistente (`CPU | GPU | RAM | DISCO | PROC`), `ComboBox` estilizado nos 4 temas (corrige `KI-007`), novas telas `F21`, `F22`, `F23`, `F24`, `F25`, sparkline 60s na `Início`, badges de ciclo de vida da ação, reciclagem virtualizada e redução de Working Set.

### Fase 5 — Testes Automatizados, Auditoria Independente, Benchmarks, Empacotamento e Entrega 4.0
- Expandir testes unitários, integração e segurança (incluindo suíte adversarial completa do `AppUpdaterService`, `AdminBroker`, `ActionLedger`, `WorkloadRulesService`, `SessionAgentService`).
- Executar `dotnet build -c Release -warnaserror`, `dotnet test`, `dotnet package list --vulnerable`, `check_kit.py`, `test_contracts_v4.py`, `test_negative_gates.py`, `--smoke-test`, `--render-audit`, `--idle-bench`.
- Invocar subagente independente `Independent Security & Code Auditor`, corrigir achados críticos/altos/médios e reexecutar regressão.
- Publicar `win-x64`, compilar `IGNITE_Setup_x64.exe` (Inno Setup 4.0 preservando AppId 3.1 para upgrade limpo), gerar `IGNITE_v4.0.0-dev_Portable_win-x64.zip` e `IGNITE_v4.0.0-dev_ENTREGA_COMPLETA.zip`, validar extração limpa e produzir relatórios finais.

---

## 3. Rubrica Ponderada de Pontuação (Seção 2 do Prompt 4.0)

| Dimensão | Peso | Critério para Nota >= 9,0 | Regra de Honestidade |
|---|---:|---|---|
| **Execução efetiva das ações** | 25% | Handlers reais implementados, readback independente, Action Ledger + CAS rollback, zero botão simulado, testes E2E isolados aprovados para ações R0/R1/R2 | Ações bloqueadas por hardware/VM são separadas no denominador entre *implementado e testado* vs *homologação física/VM pendente* |
| **Segurança estrutural** | 20% | 0 drivers de kernel proibidos, 0 CVEs, pipe tipado com ACL/SID/nonce/rate-limit, SQLite Backup API, `WinVerifyTrust` + Ed25519/RSA no updater, auditoria independente sem achados Críticos/Altos | Nunca contornar assinatura, UAC, SmartScreen ou anti-cheat |
| **Arquitetura** | 15% | Separação limpa Core/Recovery/Hardware/Monitor/Benchmark/Windows/Broker/Desktop, `ActionExecutionService` unificado, 0 warnings `-warnaserror`, build determinístico | Acoplamento e complexidade auditados independentemente |
| **Cobertura funcional** | 15% | Todos os 25 módulos (`F01`–`F25`) implementados e integrados ao backend real; 59 ações mapeadas com estado real; 110 ACs auditados | ACs dependentes de hardware/VM/jogos/cert marcados `BLOCKED` com precisão |
| **Interface e usabilidade** | 10% | Shell 4.0 fiel aos 21 mockups + atlas, 4 temas sem defeito (`KI-007` resolvido), mini-header, splash, HUD externo, acessibilidade e captura real `--render-audit` | Inspeção visual real dos PNGs gerados |
| **Desempenho** | 10% | Overhead medido em múltiplas execuções reais (`--idle-bench`, modo bandeja/ativo), redução real de RAM/CPU vs 3.1, zero freeze na UI | Benchmarks em jogos reais registrados como `BLOCKED` se não executados |
| **Distribuição** | 5% | Executável x64 + AdminBroker + Setup Inno 4.0 + Portátil + ZIP completo validado em pasta limpa + SBOM + SHA-256 + pipeline `F25` + guia de assinatura/feed | Sem certificado Authenticode real / feed público live → `DEV / RELEASE_BLOCKED` (nota limitada honestamente na prontidão pública) |
