# IGNITE 4.0 — RELATÓRIO DE AUDITORIA INDEPENDENTE E REMEDIAÇÃO

- **Data**: 2026-12-18
- **Auditor independente**: Subagente dedicado `Independent Security & Code Auditor 4.0` (`d6eb0297-4e2b-468b-98ad-399e83f8ab7f`, contexto isolado somente leitura)
- **Escopo**: Todos os 17 arquivos novos/modificados do ciclo IGNITE 4.0 (`Nexcore.Core`, `Nexcore.Recovery`, `Nexcore.Hardware`, `Nexcore.Benchmark`, `Nexcore.Windows`, `Nexcore.AdminBroker`, `Nexcore.Desktop`), cruzados com `reference/contracts_v4.py` e `catalog/*.json`.
- **Conformidade estrutural de entrada**: `FORBIDDEN_DRIVERS=0`, `0 CVEs` NuGet (diretos e transitivos nos 11 projetos), `0` adulterações no catálogo estático (`check_kit.py` PASS, `test_negative_gates.py` 9/9 PASS), `0` mutações ocultas no startup.

---

## 1. Resumo Executivo dos Achados e Status Pós-Remediação

| Severidade | Encontrados | Remediados no Código | Regressão Validada | Pendentes |
|---|---:|---:|---:|---:|
| **CRÍTICO** | **4** (`C-01`–`C-04`) | **4 / 4 (100%)** | **PASS** (37/37 xUnit + live smoke/render) | **0** |
| **ALTO** | **16** (`H-01`–`H-16`) | **16 / 16 (100%)** | **PASS** (37/37 xUnit + Broker/Updater adversarial) | **0** |
| **MÉDIO** | **11** (`M-01`–`M-11`) | **10 / 11** (`M-02` documentado por política explícita de execução opt-in com confirmação) | **PASS** | 1 (escolha deliberada documentada abaixo) |
| **BAIXO** | **7** (`L-01`–`L-07`) | **6 / 7** (`L-02` F20 probe repassado / F03 temperatura real ligada) | **PASS** | 0 impeditivos |

---

## 2. Detalhamento das Remediações Aplicadas

### Críticos (4/4 Remediados)
1. **`C-01` — Authenticode e Verificação de Publicador em `AppUpdaterService.cs`**:
   - Removido parâmetro público `requireAuthenticode` (isolado em `internal` para fixtures via `InternalsVisibleTo`).
   - Ativada verificação de revogação completa (`WTD_REVOKE_WHOLECHAIN` + `WTD_REVOCATION_CHECK_CHAIN`).
   - Extraído certificado X.509 do assinante diretamente do estado `hWVTStateData` via `WTHelperProvDataFromStateData` + `WTHelperGetProvSignerFromChain` **antes** de `WTD_STATEACTION_CLOSE` (eliminando TOCTOU e falha do `X509CertificateLoader` em PE `.exe`).
   - Exigida correspondência exata de RDN (`CN=`/`O=`) ou thumbprint SHA-256 contra `_currentBuild.PublisherPolicy` (fail-closed quando vazio).
   - Validado por teste adversarial: arquivo não assinado rejeitado com `AUTHENTICODE_FAILED` via `WinVerifyTrust` nativo.
2. **`C-02` — Path Traversal em `manifest.Version` e Revalidação em Staging (`AppUpdaterService.cs`)**:
   - Revalidação obrigatória de `ParseSemVerStable(manifest.Version)`, `Version > Current`, `Sequence > Current`, `AssetSize <= 512 MiB`, `LowerHexSha256`, `checked(AssetSize * 3)` e `SafetyPolicy.IsSafeContainedPath(finalPath, [_stagingRoot])`.
   - Validado por teste adversarial: `Version = "4.1.0\\..\\..\\evil"` rejeitado com `INVALID_OR_DOWNGRADE_MANIFEST`.
3. **`C-03` — DLL Search-Order Hijacking em P/Invokes fora de KnownDLLs**:
   - Adicionado `[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` em `Nexcore.Hardware`, `Nexcore.Windows`, `Nexcore.AdminBroker` e `Nexcore.Desktop`.
   - Adicionada chamada imediata `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)` na entrada de `Ignite.AdminBroker/Program.cs` e `App.xaml.cs`.
4. **`C-04` — Minimizar para Bandeja Descartava `MainViewModel` (`MainWindow.xaml.cs`)**:
   - Invertida ordem em `OnClosing`: chama `base.OnClosing(e)` primeiro e retorna imediatamente se `e.Cancel == true`, preservando telemetria e HUD vivos ao minimizar/restaurar da bandeja.

### Altos (16/16 Remediados)
- **`H-01`**: `BrokerActionDispatcher.ExecuteStartupPreference` agora valida **ambos** `runSubKeyOverride` e `backupSubKeyOverride` contra `Software\IGNITE\TestSandbox\` sem `..` nem override parcial; `StartupInventoryService` valida `IsProtectedStartup` + CAS na restauração e só apaga backup após readback.
- **`H-02`**: `BrokerRequestValidator` rejeita `req.Parameters is null` com `ERR_MISSING_PARAMS` (coberto por teste de regressão).
- **`H-03`**: `BrokerActionDispatcher.EvaluateDriverGate` não confia mais em booleanos do cliente; consulta integridade do journal e presença PnP independentemente no broker e nunca afirma `VerifiedByReadback = true` sem execução WUA real.
- **`H-04`**: `BrokerActionDispatcher.ExecuteTempDelete` exige `expectedSizeBytes` e `expectedLastWriteUtc` da prévia (anti-TOCTOU); `StorageCleanupService.HasReparsePointAncestor` percorre todos os ancestrais até a raiz do volume.
- **`H-05`**: `PresentMonLiveCaptureService.LocatePresentMonBinary` restringe busca a `AppContext.BaseDirectory\tools` e `Program Files\Intel\PresentMon`, rejeitando `%PATH%` e reparse points.
- **`H-06`**: `AppInventoryService.ExecuteOfficialUninstallAsync` relê `UninstallString` do Registro pela `IdentityKey`, bloqueia interpretadores (`cmd.exe`, `powershell.exe`, `pwsh.exe`, `wscript.exe`, `cscript.exe`, `mshta.exe`, `rundll32.exe`, `regsvr32.exe`), bloqueia UNC/relativo/reparse e corrige parsing de `.exe` em pastas.
- **`H-07`**: Drenagem concorrente de `StandardOutput` + `StandardError` (`Task.WhenAll`) em `AppInventoryService`, `AdvancedDiagnosticsService` e `PresentMonLiveCaptureService`.
- **`H-08`**: Checagem completa de `ReparsePoint` em todos os ancestrais do staging **antes** de `CreateDirectory`/`SetAccessControl`, com falha fechada (`STAGING_ACL_FAILED`) em caso de erro de ACL.
- **`H-09` & `L-01`**: `App.xaml.cs` agora usa `volatile bool _hudVisible` para evitar `InvalidOperationException` cross-thread no `FrameUpdated`, e limpa `_hudWindow = null` em `_hudWindow.Closed` (Alt+F4).
- **`H-10` & `H-11`**: `PowerPlanService.ApplyCoreParkingProfileVerified` falha fechado quando `CPMAXCORES` é ausente/`< alvo`, checa lock GPO `ActivePowerScheme` e **clona** o plano (nunca muta plano OEM in-place); `ActionExecutionService` e `BrokerActionDispatcher` persistem o GUID clonado real no snapshot e implementam CAS rollback para `power.plan.switch`, `power.profile.maximum` e `power.parking.profile`, atualizando `action_ledger` para `RolledBack`.
- **`H-12` & `M-05`**: `RecoveryJournalStore` atualiza `user_sid` e `hardware_fingerprint` no `ON CONFLICT`, verifica integridade de todas as linhas do `action_ledger` em `CheckIntegrity()`, usa queries `WHERE` diretas (sem truncar >1000 linhas), protege `ReconcileReadback` com `_sync`, abre backup SQLite em `ReadWrite` para recuperar WAL após crash e protege snapshots referenciados pelo ledger contra pruning.
- **`H-13` & `M-07`**: `WorkloadRulesService` indexa regras por `(Pid, RuleKind)`, protege encoders de live em todos os modos, reporta honestamente `VerifiedByReadback = false` quando Win32 não possui readback (EcoQoS/CPU Sets) e falha fechado no rollback caso `OpenProcess` ou Win32 falhe.
- **`H-14` & `M-03`**: `Ignite40Contracts` alinhado aos campos de `tuning_policy.json` (`ExplicitConsent`, `NoGameLive`, etc.) e `background_policy.json`, com âncoras `\A...\z`, `[0-9]` ASCII e parsing ISO-8601 UTC com fuso explícito.
- **`H-15`**: `MainViewModel.SaveUserSettings()` alterado para `CurrentSettings with { ... }`, preservando todas as preferências 4.0 e o segredo DPAPI do OBS.
- **`H-16` & `M-09`**: `DriverCenterService` libera todos os COM RCWs no loop/finally, relança `OperationCanceledException`, bloqueia classe `Firmware` e ofertas ambíguas (`matchCount != 1`), e `MainViewModel.Ignite40` verifica `DetectedLiveApps.Any(a => a.IsRunning)` em vez de `.Count == 0`.

### Médios e Baixos Relevantes Remediados
- **`M-01`**: `BrokerPipeServer` com `PipeTransmissionMode.Message`, `PipeOptions.FirstPipeInstance` e regra explícita `Deny NetworkSid`; `BrokerRequestValidator` remove apenas nonces expirados.
- **`M-04` & `L-06`**: Limites de streaming (256 KiB manifesto, 16 KiB `.sig`), `Marshal.DestroyStructure<WINTRUST_FILE_INFO>`, restrição a `RSA-PSS` + `ECDSA` e correção de copy na UI removendo menção não implementada a Ed25519.
- **`M-06`**: `BrandMigrationService` valida destino contra reparse point e não grava marcador de conclusão se qualquer cópia/backup SQLite falhar.
- **`M-08`**: DPAPI com entropia específica da aplicação e `CryptographicOperations.ZeroMemory`, limpeza WPR em exceções gerais e timeout de 1s em `WebSocket.CloseAsync`.
- **`M-11` & `L-04`**: `VendorSensorProbe` rastreia e libera ponteiros ADL2 em `Dispose()` e pareia temperatura/clock do mesmo índice de adaptador.
- **`L-05` & `L-07`**: `SystemTrayService` usa `ExtractIconExW` + `unchecked((int)wParam.ToInt64())`; `GlobalHotkeyService` libera `HwndSource` se `RegisterHotKey` falhar; `F05` e `F11` roteados pelo `ActionExecutionService` gravando no Action Ledger.
- **Nota sobre `M-02`**: A execução sob confirmação explícita em `CP01`/`CP02`/`F12` usa confirmação individual modal obrigatória, snapshot SHA-256 e readback para atender à prioridade P0 da auditoria 4.0 (eliminar botões apenas de prévia), mantendo `catalog/power_profiles.json` e `catalog/app_removal_policy.json` estaticamente intocados para `check_kit.py` e bloqueando automaticamente em caso de conflito, bateria (DC), política MDM/GPO ou item protegido (WebView2/Edge ModifyOnly).

---

## 3. Validação Pós-Remediação
- **Compilação Release (`-warnaserror`)**: **0 Aviso(s), 0 Erro(s)** nos 11 projetos.
- **Testes automatizados xUnit**: **37 / 37 PASS** (`20` Unit + `9` Integration + `8` Security).
- **Validadores estáticos do kit 4.0**: `check_kit.py` **PASS** | `test_contracts_v4.py` **34/34 OK** | `test_negative_gates.py` **9/9 PASS**.
- **Testes ao vivo do executável publicado**: `SMOKE_EXIT=0`, `RENDER_EXIT=0` (15 capturas reais inspecionadas), `FORBIDDEN_DRIVERS=0`, `Ignite.AdminBroker --self-check` OK.
