# BUILD_AND_TEST_REPORT.md — Relatório de Compilação e Testes NEXCORE 2.1

- **Data (UTC)**: 2026-12-17
- **Ambiente**: Microsoft Windows 11 Pro 10.0.26300 (Build 26300, x64) | AMD Ryzen 5 2600 (6C/12T) | AMD Radeon RX 6650 XT | 23,95 GB RAM
- **Toolchain**:
  - `.NET SDK`: `10.0.405` (MSBuild `18.9.25+13555f31c`)
  - `.NET Runtime`: `10.0.16` (`Microsoft.NETCore.App`, `Microsoft.WindowsDesktop.App`)
  - `Inno Setup`: `6.7.3` (`ISCC.exe`)
  - `Windows SDK SignTool`: `10.0.26100.0` (x64)
  - `Git`: `2.56.1.2`
  - `Python`: `3.13`

## 1. Compilação e Restauração

| Etapa | Comando | Resultado | Evidência |
|---|---|---|---|
| Referência matemática C# | `dotnet build -c Release && dotnet run -c Release --no-build` (`reference/FrameMath`) | **PASS** | `0` avisos, `0` erros; saída `PASS: C# deterministic frame-math fixtures` |
| Restauração com lockfiles | `dotnet restore Nexcore.sln --locked-mode` | **PASS** | `LOCKED_EXIT=0` (todos os 11 projetos com `packages.lock.json`) |
| Compilação Release | `dotnet build Nexcore.sln -c Release --no-restore` (`TreatWarningsAsErrors=true`) | **PASS** | `0` avisos, `0` erros (`reports/logs/build_release.log`) |
| Publicação Desktop x64 | `dotnet publish src/Nexcore.Desktop -c Release -r win-x64 --self-contained true` | **PASS** | `PUB_DESKTOP_EXIT=0` → `artifacts/publish/win-x64/NEXCORE.exe` |
| Publicação AdminBroker x64 | `dotnet publish src/Nexcore.AdminBroker -c Release -r win-x64 --self-contained true` | **PASS** | `PUB_BROKER_EXIT=0` → `artifacts/publish/win-x64/Nexcore.AdminBroker.exe` |
| Instalador Inno Setup x64 | `ISCC.exe installer/NEXCORE.iss` | **PASS** | `ISCC_EXIT=0` → `artifacts/installer/NEXCORE_Setup_x64.exe` (46,47 MB) |
| Pacote Portátil win-x64 | `Compress-Archive artifacts/publish/win-x64/*` | **PASS** | `artifacts/NEXCORE_v2.1.0-dev_Portable_win-x64.zip` (61,99 MB) |

## 2. Execução de Testes Automatizados e Ao Vivo

| Suíte | Total | PASS | FAIL | Duração | Log |
|---|---:|---:|---:|---:|---|
| `validation/check_kit.py` (estático v2.1) | 1 | 1 | 0 | <0,1 s | `validation/` |
| `validation/test_frame_math.py` (Python) | 7 | 7 | 0 | 0,001 s | `validation/` |
| `reference/FrameMath` (C# .NET 10) | 1 | 1 | 0 | <0,1 s | console |
| `Nexcore.Tests.Unit` (xUnit) | 9 | 9 | 0 | 264 ms | `reports/logs/test_release.log` |
| `Nexcore.Tests.Integration` (xUnit — Windows real + IPC) | 3 | 3 | 0 | 1 s | `reports/logs/test_release.log` |
| `Nexcore.Tests.Security` (xUnit — Adversarial IPC/TOCTOU) | 2 | 2 | 0 | 203 ms | `reports/logs/test_release.log` |
| `Nexcore.AdminBroker.exe --self-check` (executável publicado) | 1 | 1 | 0 | <0,2 s | `BROKER_EXIT=0` |
| `NEXCORE.exe --smoke-test` (execução real WPF publicada) | 1 | 1 | 0 | 8,39 s | `NEXCORE_EXIT=0`, Working Set `28,3 MB`, Private `8,19 MB` |

## 3. Falhas Detectadas e Corrigidas Durante Desenvolvimento
1. **PRE-01 (`CA1861` em `reference/FrameMath/Program.cs`)**: corrigido com coleções locais; retestado `PASS`.
2. **SEC-01 (`NU1903` — `GHSA-2m69-gcr7-jv3q` em `SQLitePCLRaw.lib.e_sqlite3 2.1.11`)**: corrigido fixando explicitamente `SQLitePCLRaw.lib.e_sqlite3 2.1.14`; reauditoria confirmou `0` vulnerabilidades.
3. **CODE-01 (`CA1001` em `MainViewModel`)**: implementado `IDisposable` para descartar `_activeOpCts` e desinscrever `_monitor.FrameUpdated`.
4. **IPC-01 (`NamedPipeServerStreamAcl` + `PipeOptions.CurrentUserOnly`)**: conflito detectado pelo teste de integração real; corrigido mantendo `PipeSecurity` explícito com ACL restrita ao SID do usuário atual; teste reexecutado com `PASS`.
5. **SCRIPT-01 (`??` em `scripts/sign.ps1` sob PowerShell 5.1)**: corrigido com `if/else` compatível com PS 5.1; reexecutado com `PASS`.
