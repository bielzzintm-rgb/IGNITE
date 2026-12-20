# IGNITE 5.1 — Plano Incremental de Engenharia (`Saúde do PC`)

**Data**: 2026-12-18  
**Baseline preservado**: IGNITE 4.0 (`backup/ignite-4.0-pre-5.1`, commit `f6e37f6`, tag `v4.0.0-ignite-dev`)  
**Workspace**: `d:\Antigravity Projetos\NEXCORE` (`Nexcore.sln`, C# / `.NET 10 LTS` / WPF / MVVM)  
**Executor**: Gemini (execução em fases + checkpoints) + Auditoria Independente separada (`research` subagent em contexto isolado)

---

## 1. Inventário Real 4.0 vs Delta IGNITE 5.1

| Dimensão | Baseline IGNITE 4.0 (Real) | Alvo IGNITE 5.1 (Kit Validado) | Delta Real a Implementar |
|---|---|---|---|
| Solução / Stack | 11 projetos C#/.NET 10 WPF/MVVM, 0 warnings (`-warnaserror`), 0 CVEs NuGet | Preservar 100% da arquitetura, namespaces, Broker, Agente, Action Ledger, 4 temas | Evolução incremental; **zero novos pacotes NuGet**; **zero drivers de kernel** |
| Navegação Principal | 9 áreas + rodapé `Configurações` (25 módulos `F01`–`F25`) | **10 áreas** + rodapé `Configurações` (**30 módulos `F01`–`F30`**) | Adicionar **`Saúde do PC`** (`shield-check`) em `MANUTENÇÃO` entre `Sistema` e `Recuperação`, com 5 subabas (`Visão geral`, `Segurança`, `Reparação`, `Limpeza`, `Diagnóstico`) + atalho `"Analisar saúde"` e status na `Início` (`F01`) |
| Ações no Catálogo | 59 ações (`F01`–`F25`) | **94 ações** (`+35` ações em `F26`–`F30`) | Implementar serviços tipados e comandos UI/Broker para todas as 35 novas ações mantendo `catalog/actions.json` imutável (`approved:false`, `automatic:false`) |
| Critérios de Aceitação | 110 ACs (`AC01`–`AC110`) | **152 ACs** (`AC01`–`AC152`, `+42` ACs) | Preservar regressão 100% de `AC01`–`AC110` + implementar e testar `AC111`–`AC152` com rastreabilidade honesta em `TRACEABILITY_5.1.csv` |
| Motor Antimalware | Não existia | **ClamAV independente sob demanda** + adaptador opcional **Microsoft Defender** + complementos bloqueados por gate (`YARA-X`, `MSERT`) | `ClamAvEngineService` (package gate, parser nativo CVD 512 bytes, FreshClam, runner isolado `clamscan` sem `--remove/--move/--copy`), `SecurityCenterProbeService` (WSC/Defender read-only, sem alterar proteções) |
| Cofre de Quarentena | Não existia | **Cofre local exclusivo ClamAV** (`AES-256-GCM` + DPAPI + ACL + journal SQLite + 10 checagens de identidade + purga irreversível R2, sem restauração de malware) | `QuarantineVaultService` + tabela SQLite `quarantine_vault_records` + testes de injeção de falha |
| Integridade e Armazenamento | `F11` (limpeza temp), `F16` (event log) | **SFC + DISM** (`DISM RestoreHealth` obrigatório antes de `SFC /scannow`), **Diagnóstico SSD/HDD (WMI Storage)**, **CHKDSK** (`/scan` online + `/f` R2), **Limpeza seletiva + Component Store** (proibido `/ResetBase`) | `WindowsRepairService`, `StorageDiagnosticsService`, `SelectiveCleanupService` (reutilizando `StorageCleanupService` de `F11` sem duplicar código) |
| Fila Global e Pós-Infecção | Action Ledger + Recovery Journal | **Mutex global de manutenção pesada** + tabela SQLite `maintenance_jobs` + **Recuperação pós-infecção** (`F30`) | `MaintenanceQueueService` + `PostInfectionRecoveryService` + bloqueio de tuning durante infecção ativa/grave |
| Pendências 4.0 a Fechar | `L-02` (`F20` sem receber probe de vendor GPU) e `M-02` (documentação de política) | Fechadas com evidência | Injetar `HardwareMetricsProvider.LastVendorGpuProbe` em `TuningCenterService.InspectPlatform` |

---

## 2. Invariantes de Segurança e Regras Invioláveis

1. **Independência do Motor ClamAV (`AC131`–`AC139`)**: O ClamAV opera integralmente mesmo com Microsoft Defender ausente, desativado ou gerenciado; nunca reivindica proteção residente em tempo real; nunca registra o IGNITE no WSC; nunca desativa/altera Defender, antivírus de terceiros, firewall, Tamper Protection, exclusões ou Windows Update.
2. **Isolamento do Runner (`AC137`–`AC138`)**: `clamscan.exe` e `freshclam.exe` só são invocados via `ProcessStartInfo.ArgumentList` com `UseShellExecute=false`, validação canônica de caminho (rejeitando UNC, dispositivo `\\.\`, reparse point, ADS, escape de caminho) e **proibição absoluta** de `--remove`, `--move`, `--copy`, daemon ou argumentos livres.
3. **Cofre Transacional Fail-Closed (`AC140`–`AC144`)**: Exclusivo para achados confirmados do ClamAV com engine `ready` (DB válida `<= 48h`), consentimento explícito por item (R2) e todas as 10 verificações de identidade (`LocalRegularFile`, `AuthorizedScope`, `HandleIdentity`, `Hash`, `NotActive`, `NoProtectedFile`, `NoReparse`, `NoHardlink`, `NoAds`, `NoUnc`). Cópia cifrada em `AES-256-GCM` com chave protegida via DPAPI (`CryptProtectData`), flush durável (`Flush(true)`), revalidação antes de remover original, readback independente (`IsolatedVerified`/`Partial`/`Inconclusive`), sem botão de restaurar malware e **nunca removido silenciosamente na desinstalação**.
4. **Ordem de Reparo & Proibições (`AC119`–`AC125`, `AC148`)**: `DISM RestoreHealth` verificado obrigatório antes de `SFC /scannow`; nunca encerrar `TrustedInstaller`/`TiWorker`; nunca passar `/ResetBase` no Component Store; nunca usar `chkdsk /r /x /f` por padrão ou forçar desmontagem; nunca tocar em `Downloads`, arquivos pessoais, saves, logs de Segurança ou pastas de antivírus.
5. **Segurança da Máquina Hospedeira**: Nenhum teste automatizado executa mutação destrutiva no Windows do usuário (`DISM /RestoreHealth`, `sfc /scannow`, `chkdsk /f`, criação de arquivo EICAR ou instalação real de ClamAV no host). Testes reais de cofre utilizam arquivo temporário inofensivo (`IGNITE_BENIGN_QUARANTINE_TEST_SAMPLE`) em diretório isolado em `%TEMP%`.
6. **Integridade do Kit Estático (`validation/check_kit.py`)**: `catalog/*.json`, `catalog/*.csv`, `assets/*.png` e `baseline_4.0/` permanecem 100% preservados; evidências de execução vão em `TRACEABILITY_5.1.csv` e `reports/`.

---

## 3. Fases de Implementação Incremental

- **Fase 0 (Etapa Zero — Atual)**: Preservação baseline 4.0, importação/validação do kit 5.1 (`check_kit.py`, `test_contracts51.py`, `test_negative_gates51.py`), criação de `PLAN_5.1.md`, `TRACEABILITY_5.1.csv`, `IMPLEMENTATION_STATUS.md` e commit checkpoint.
- **Fase 1 — Contratos 5.1, SQLite Vault/Jobs, Segurança & ClamAV (`F26`, `F27`, `F30`)**:
  - `src/Nexcore.Core/Contracts/Ignite51Contracts.cs` (porta 1:1 de `reference/contracts51.py`).
  - `src/Nexcore.Recovery/RecoveryModels.cs` & `RecoveryJournalStore.cs` (tabelas `quarantine_vault_records` e `maintenance_jobs` com integridade SHA-256).
  - `src/Nexcore.Windows/Services/SecurityCenterProbeService.cs` (WSC + Defender read-only + preflight Offline Scan).
  - `src/Nexcore.Windows/Services/ClamAvEngineService.cs` (Package Gate, parser CVD 512B, FreshClam, runner isolado `clamscan`, classificadores multilíngues + descritores `YARA-X`/`MSERT`).
  - `src/Nexcore.Windows/Services/QuarantineVaultService.cs` (Cofre `AES-256-GCM` + DPAPI + ACL + 10 checks Win32 `GetFileInformationByHandle` + fault hooks + purga R2).
- **Fase 2 — Reparação Windows, SSD/SMART, CHKDSK, Limpeza Seletiva, Fila Global & Pós-Infecção (`F28`, `F29`, `F30`) + AdminBroker 5.1 + `L-02`**:
  - `src/Nexcore.Windows/Services/MaintenanceQueueService.cs` (mutex global + detecção de conflitos jogo/live/servicing/pending-reboot/infecção + reconciliação pós-crash).
  - `src/Nexcore.Windows/Services/WindowsRepairService.cs` (SFC/DISM diagnóstico vs reparo + sequência `DISM -> SFC` + CBS correlation).
  - `src/Nexcore.Windows/Services/StorageDiagnosticsService.cs` (WMI `MSFT_PhysicalDisk` + `MSFT_StorageReliabilityCounter` sem driver de kernel + `chkdsk /scan` online + `/f` R2).
  - `src/Nexcore.Windows/Services/SelectiveCleanupService.cs` (reutilizando `StorageCleanupService` + `DISM /AnalyzeComponentStore` + `/StartComponentCleanup` sem `/ResetBase`).
  - `src/Nexcore.Windows/Services/PostInfectionRecoveryService.cs` (inventário Run/Tasks/Services/Proxy/DNS/hosts + gate anti-tuning em infecção grave).
  - Atualização de `Nexcore.AdminBroker` (operações 5.1 allowlisted + rejeições adversariais) e correção de `L-02` (`TuningCenterService`).
- **Fase 3 — Interface WPF 5.1 (10 Áreas, `Saúde do PC`, 4 Temas)**:
  - Bump de versão `5.1.0` (`Directory.Build.props`), cópia de catálogos 5.1 no `.csproj`, `IconShieldCheck` em `Icons.xaml`, `NavigationRegistry` (10 áreas / 30 módulos).
  - `MainViewModel.Ignite51.cs`, telas completas `F26`–`F30` em `MainWindow.xaml`, atualização de `Início` (`F01` com `"Analisar saúde"` e status de saúde) e extensão de `--render-audit` para capturar todas as novas telas nos 4 temas.
- **Fase 4 — Testes Automatizados, Auditoria Independente, Build Release, Instalador 5.1 e Validação em Pasta Limpa**:
  - Novos testes xUnit (Unit + Integration + Security/Fault Injection) + regressão integral dos 37 testes 4.0 + 3 validadores Python.
  - Auditoria independente por subagente isolado (`research`) + correção de achados + reexecução completa.
  - Publicação `win-x64` self-contained, `--smoke-test`, `--render-audit` (inspeção visual real), 2x `--idle-bench`, Inno Setup `IGNITE_Setup_x64.exe` v5.1.0.0 (preservando `AppId` 4.0→5.1 e preservando o cofre na desinstalação), portátil ZIP, SBOM CycloneDX, `SHA256SUMS_5.1.txt`, pacote `ENTREGA_COMPLETA.zip` validado após extração limpa e relatórios finais honestos (`AUDIT_FINDINGS.md`, `TEST_RESULTS.md`, `RELEASE_EVIDENCE.md`, `SCORECARD_5.1.md`, `HANDOFF.md`).

---

## 4. Política de Dependências & Riscos

- **Dependências NuGet**: Zero novas dependências; reutilização integral de `.NET 10` (`System.Security.Cryptography.AesGcm`, `ProtectedData`/Win32 DPAPI, `System.Management`, `Microsoft.Data.Sqlite`, `System.Text.Json`).
- **Pendências Externas Conhecidas (classificadas honestamente como `BLOCKED` até ambiente dedicado)**:
  1. Certificado Authenticode EV/OV comercial para assinatura de produção.
  2. Feed HTTPS assinado Ed25519 + pacote oficial Cisco Talos ClamAV publicado com manifesto assinado e revisão jurídica GPLv2 para distribuição.
  3. Validação com amostra EICAR oficial e reparos reais DISM/SFC/CHKDSK em VM Windows limpa/isolada (proibidos no PC diário do usuário).
  4. Benchmarks pareados de jogos reais (`>= 5` pares PresentMon) e hardware multi-vendor Intel/NVIDIA/ARM64.
