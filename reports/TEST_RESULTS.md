# IGNITE 5.1 — RELATÓRIO DE COMPILAÇÃO, TESTES E TELEMETRIA DE EXECUÇÃO

**Data**: 2026-12-18  
**Versão**: `IGNITE 5.1.0-dev` (`AssemblyVersion 5.1.0.0`)  
**Ambiente de validação**:
- **SO**: Windows 10/11 x64 (host de desenvolvimento AMD)
- **GPU real medida**: AMD Radeon RX 6650 XT (Driver Adrenalin / `atiadlxx.dll` Overdrive 8)
- **Discos reais medidos**: SanDisk SSD PLUS 480GB (SATA SSD) + WDC WD5000LPVX-08V0TT5 (SATA HDD)
- **SDK .NET**: `.NET 10.0 LTS` (`dotnet build/test/publish` com `-warnaserror`)
- **Instalador**: `Inno Setup 6.7.3` (`ISCC.exe`)

---

## 1. Validadores Estáticos e de Contrato do Kit IGNITE 5.1

| Validador | Comando | Resultado | Evidência |
|---|---|---|---|
| Integridade do Kit | `python validation/check_kit.py` | **PASS** | `152 AC, 94 actions, 161 sources, 30 modules, 12 PNGs + atlas; intact baseline hashes; static checks only.` |
| Contratos 5.1 (Python) | `python validation/test_contracts51.py` | **PASS** | `Ran 36 tests in 0.004s — OK` |
| Portões Negativos 5.1 | `python validation/test_negative_gates51.py` | **PASS** | `PASS: 11 active catalog tamper cases rejected` |

---

## 2. Compilação Release, Vulnerabilidades e Suíte xUnit (`-warnaserror`)

| Verificação | Comando | Resultado | Detalhes |
|---|---|---|---|
| Auditoria de Pacotes NuGet | `dotnet list Nexcore.sln package --vulnerable --include-transitive` | **PASS** | **0 pacotes vulneráveis** nos 11 projetos da solução |
| Build Release estrito | `dotnet build Nexcore.sln -c Release -warnaserror --no-restore` | **PASS** | **0 erros, 0 avisos** |
| Testes Unitários | `Nexcore.Tests.Unit` | **PASS** | **43 / 43 aprovados** (contratos 3.1, 4.0 e 5.1, `FrameMath`, `NavigationRegistry` 10 áreas / 30 módulos, parsers SFC/DISM/ClamAV/CHKDSK) |
| Testes de Integração | `Nexcore.Tests.Integration` | **PASS** | **16 / 16 aprovados** (probes reais Windows, planos de energia, WMI SSD/HDD, `SecurityCenterProbe`, `ActionExecutionService` + SQLite WAL, `BrandMigrationService`, `MaintenanceQueueService`) |
| Testes de Segurança & Fault Injection | `Nexcore.Tests.Security` | **PASS** | **14 / 14 aprovados** (broker ACL/allowlist/replay, `AppUpdaterService` 12 cenários adversariais, `QuarantineVaultService` AES-GCM/DPAPI + `SetFileInformationByHandle` + fault injection de corrupção/órfão/reconciliação, lock global, `SelectiveCleanup`, `PostInfectionRecovery`) |
| **Total xUnit** | `dotnet test Nexcore.sln -c Release -warnaserror --no-restore` | **PASS** | **73 / 73 aprovados (100%), 0 falhas, 0 pulados** |

---

## 3. Publicação Self-Contained, Self-Check do Broker e Drivers Proibidos

| Verificação | Resultado | Evidência |
|---|---|---|
| Publicação `win-x64` (`IGNITE.exe` + `Ignite.AdminBroker.exe`) | **PASS** | `artifacts/publish/win-x64/IGNITE.exe` (`5.1.0.0`, `263.168 B`), `Ignite.AdminBroker.exe` (`5.1.0.0`, `162.816 B`) |
| Varredura de Drivers de Kernel Proibidos | **PASS** | `FORBIDDEN_DRIVERS=0` (zero `.sys`, zero `WinRing0`, `InpOut`, `RTCore`, `MsIo`, `ene.sys`) |
| Self-Check do AdminBroker | **PASS** | `Ignite.AdminBroker.exe --self-check` → `IGNITE AdminBroker v5.1.0 \| Protocol=1 \| AllowlistedOps=19 \| Mode=TypedVerifiedDispatch` |
| Instalador Windows (`Inno Setup 6.7.3`) | **PASS** | `artifacts/installer/IGNITE_Setup_x64.exe` (`FileVersion=5.1.0.0`, `49.689.628 B` / `47,39 MB`), preserva `AppId` de upgrade 3.1/4.0→5.1 e preserva `%LOCALAPPDATA%\IGNITE` + Cofre na desinstalação (`AC144`) |
| Pacote Portátil `win-x64` | **PASS** | `artifacts/IGNITE_v5.1.0-dev_Portable_win-x64.zip` (`66.085.124 B` / `63,02 MB`) |

---

## 4. Telemetria Real & Benchmarks de Overhead (`--idle-bench`)

Executados 2 ciclos independentes contra o binário publicado `artifacts/publish/win-x64/IGNITE.exe --idle-bench` (`reports/idle_bench_51_run1.txt` e `reports/idle_bench_51_run2.txt`):

| Cenário | Execução 1 | Execução 2 | Observação Técnica Honesta |
|---|---:|---:|---|
| **UI Visível em Idle (15s)** | CPU `3,36%` · WS `116,6 MB` · Private `175,8 MB` · `24` threads · `1948` handles | CPU `3,43%` · WS `114,7 MB` · Private `172,9 MB` · `24` threads · `1948` handles | `MainViewModel` atualiza o resumo de conflitos de manutenção (`InspectConflicts`) no ciclo de 2s da `F01`. Estável e sem vazamento entre execuções; candidato a debounce (10s) na `5.1.1` para retornar a `< 1,5%` CPU em tela aberta. |
| **Segundo Plano / Bandeja (10s)** | CPU **`0,17%`** · WS **`66,2 MB`** · Private `163,6 MB` | CPU **`0,10%`** · WS **`70,0 MB`** · Private `167,7 MB` | Overhead mínimo em segundo plano durante jogo/uso diário. |

### Leituras Reais de Hardware Verificadas em Execução Ao Vivo (Host AMD)
- **GPU AMD Radeon RX 6650 XT (ADL2 Overdrive 8 PMLog, sem driver de kernel)**: `64,0 °C` Edge / `69 °C` Hotspot / `99 MHz` GFX / `22 W` ASIC (`ignite51_10_f21.png`).
- **Armazenamento WMI (`MSFT_PhysicalDisk` -> `GetRelated("MSFT_StorageReliabilityCounter")`)**:
  - `SanDisk SSD PLUS 480GB` (SSD/SATA): `40 °C`, Wear `0%`, Erros `0`, `23.424 h` (`ignite51_09_f29.png`).
  - `WDC WD5000LPVX-08V0TT5` (HDD/SATA): `35 °C`, Wear `N/D` (corretamente sem fabricação em HDD), Erros `0`, `13.253 h`.
- **Motor ETW Nativo DXGI/D3D9 (`NativeEtwFpsSession`)**: Sessão iniciada sem injeção e sem driver (`StartTraceW`/`EnableTraceEx2` retornando `RC=0`), mantendo `DisplayedFps = N/D` quando timestamps de flip de display não são capturados.

---

## 5. Auditoria Visual Real (`IGNITE.exe --render-audit`) — 16 Telas Capturadas

Todas as **16 capturas reais** (`reports/screenshots/ignite51_01_home_purple.png` até `ignite51_16_f30_postinfection.png`) foram geradas a partir do executável publicado e inspecionadas visualmente:
- **4 temas funcionais**: Roxo IGNITE (`01`), Escuro (`02`), Claro (`03`), Alto Contraste (`04`) — emblema transparente limpo, 10 áreas + `Configurações`, 9 ações rápidas 3×3 visíveis acima da dobra, contadores reais de processos (`12–20 ativos · 136–144 ociosos`).
- **Módulos 5.1 (`F26`–`F30`)**: Visão Geral de Saúde (`05`), Verificação de Ameaças ClamAV/WSC (`06`), Cofre de Quarentena (`15`), Reparação DISM/SFC (`07`), Limpeza Seletiva (`08`), Diagnóstico SSD/CHKDSK (`09`), Pós-Infecção e Fila (`16`) — zero texto truncado em tabelas (`WrapCellTextStyle`), badges claros de risco/estado e ausência total de métricas fictícias.
- **Regressão 4.0**: Monitoramento `F21` (`10`), FPS & HUD `F22` (`11`), Tuning `F20` (`12`), Recuperação & Action Ledger `F17` (`13`), Configurações `F18` (`14`).

---

## 6. Testes Não Executados / Bloqueados por Ambiente Externo (`BLOCKED`)

1. **EICAR em VM Windows isolada (`AC116`, `AC151`, `AC152`)**: Não executado no host do usuário por proibição expressa de criar arquivos de teste de malware ou alterar proteção residente na máquina pessoal; requer VM descartável + pacote oficial assinado do ClamAV.
2. **Reparo DISM `/RestoreHealth` + `sfc /scannow` + `chkdsk /f` offline com reboot real (`AC130`)**: Validados em código, contratos, broker allowlist e parsing; mutação destrutiva/servicing real bloqueada no host pessoal, pendente em VM isolada.
3. **Instalação limpa, upgrade `4.0 -> 5.1` e desinstalação interativa em VM Windows limpa (`AC35`, `AC130`)**: Instalador compilado e verificado (`5.1.0.0`), pendente execução interativa em VM sem SDK.
4. **Benchmarks PresentMon em `>= 5` pares de jogos competitivos + live e laboratório multi-hardware Intel/NVIDIA/ARM64 (`AC22`, `AC23`, `AC37`, `AC83`, `AC85`, `AC90`, `AC109`)**: Motor pronto e verificado localmente; matriz multi-hardware e jogos reais pendentes em bancada física.
