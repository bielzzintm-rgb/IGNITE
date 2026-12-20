# IGNITE 6.0 (Revisão Fontes) — Relatório Completo de Compatibilidade e VM Limpa

- **Data UTC:** 2026-12-19
- **Versão avaliada:** `IGNITE 6.0.0-dev` (`win-x64`, `.NET 10.0.405 LTS`, self-contained)
- **Classificação da dimensão Compatibilidade:** **`8,4 / 10` — APROVADO COM ESCOPO COMPROVADO** (validado ao vivo em **2 ambientes Windows reais distintos**, incluindo **VM limpa isolada sem SDK .NET**, + **18 perfis determinísticos** em `CompatibilityMatrixTests`; hardware físico Intel/NVIDIA/Notebook bateria/Windows 10 LTSC/ARM64 permanece explicitamente listado como pendente).

---

## 1. Motor Implementado (`PlatformCompatibilityEngine` + `SystemInventoryProvider`)

- **Motor determinístico fail-closed:** `src/Nexcore.Core/Compatibility/PlatformCompatibilityEngine.cs`
  - Classifica 9 níveis de plataforma conforme `docs/05_COMPATIBILITY.md`: `Win11HomeProX64` (P0), `Win11EnterpriseX64` (P1), `Win10LtscEnterpriseX64` (P1), `Win11Arm64` (P1, somente leitura em build x64), `Win10ConsumerUnsupported`, `WindowsServerUnsupported`, `X86Unsupported`, `WineUnsupported`, `UnknownUnsupported`.
  - Avalia **14 gates granulares de compatibilidade** (`platform.os`, `security.hvci`, `telemetry.sensors`, `cpu.topology`, `cpu.parking`, `cpu.boost`, `gpu.telemetry`, `storage.smart`, `debloat.services`, `drivers.independent`, `system.hibernate`, `system.svchost`, `gaming.etw_hud`, `ui.dpi_viewport`).
- **Probes nativos reais sem driver de kernel:** `src/Nexcore.Hardware/Providers/SystemInventoryProvider.cs`
  - Detecção real de **Windows Server** (`InstallationType` + `Win32_OperatingSystem.ProductType != 1`), **Wine** (`ntdll!wine_get_version`), **Windows Sandbox** (`WDAGUtilityAccount`), **Hyper-V / VMware / VirtualBox / QEMU / Parallels / KVM**, **HVCI / Integridade de Memória** (somente leitura, nunca desativada), **Grupos de Processadores (`GetActiveProcessorGroupCount`)** para >64 threads, **Bateria vs Tomada** via Win32 `GetSystemPowerStatus`, **DPI (`GetDpiForSystem`)** e contagem de monitores (`SM_CMONITORS`).
- **Integração UI e CLI:**
  - Tela **`F16` (`Sistema > Compatibilidade`)** exibe ao vivo a matriz de 14 módulos + KPIs de plataforma/HVCI/DPI + captura atualizada em `reports/screenshots/ignite60_12_f16.png`.
  - Flag **`IGNITE.exe --compat-audit --compat-out <arquivo.json>`** executa inicialização WPF completa + 12 subsistemas reais de leitura e valida degradação graciosa sem exceções.

---

## 2. Evidência Ao Vivo — 2 Ambientes Windows Reais Testados

| Parâmetro / Verificação | Ambiente 1 — Host Físico | Ambiente 2 — VM Limpa Real (Windows Sandbox) |
|---|---|---|
| **Sistema Operacional** | `Microsoft Windows 11 Pro` (`26H2`, Build `26300`, `X64`) | **`Microsoft Windows 11 Enterprise` (`24H2`, Build `26100`, `X64`)** |
| **Isolamento / SDK .NET** | Host dev (com SDK) | **VM isolada descartável, offline (`Networking=Disable`), `DotNetSdk=False`** |
| **Hardware observado** | `AMD Ryzen 5 2600 (6C/12T)`, `23,95 GB RAM`, `AMD Radeon RX 6650 XT`, `2 monitores`, `2 discos físicos` | `4,0 GB RAM`, `VGpu=Disable`, `AMD Radeon RX 6650 XT; Microsoft Remote Display Adapter`, `0 discos físicos WMI`, `thermal_sensor=False` |
| **Tier classificado** | `Win11HomeProX64` (`write_allowed=true`) | `Win11EnterpriseX64` (`is_vm=true`, `is_windows_sandbox=true`) |
| **Instalação silenciosa (`IGNITE_Setup_x64.exe`)** | Compilado e verificado | **`PASS` (`EXIT=0`, `0` drivers `.sys`, registro Uninstall gravado)** |
| **`Ignite.AdminBroker.exe --self-check` sem SDK** | `PASS` (`v6.0.0`, `36` ops) | **`PASS` (`EXIT=0`, `v6.0.0`, `36` ops)** |
| **`IGNITE.exe --compat-audit` (`all_probes_succeeded`)** | **`PASS` (`EXIT=0`, `13` suportados, `1` leitura `svchost`)** | **`PASS` (`EXIT=0`, `6` suportados, `8` degradados/somente leitura graciosamente)** |
| **Drivers offline & prova 0-WUA** | `217` dispositivos PnP, `0` ausentes, **`0` chamadas WUA** | `64` dispositivos PnP, **`1` ausente (Cód. 28 detectado offline)**, **`0` chamadas WUA** |
| **Serviços SCM & SvcHost read-only** | `296` serviços (`55` protegidos), `43` svchost (`write=false`) | `267` serviços (`47` protegidos), `37` svchost (`write=false`) |
| **Degradação sem sensores / Defender parado** | Sensores ativos; Defender `Ativo` | `thermal=N/D`, `SMART=N/D`, `CPU Boost/Parking/Hibernate=Somente leitura (VM)`, Defender=`Serviço parado / indisponível` (nunca fingido como protegido!) |
| **Upgrade in-place preservando SQLite WAL** | N/A (host dev) | **`PASS` (`EXIT=0`, `ignite_journal.db` preservado antes e depois)** |
| **Desinstalação limpa** | N/A (host dev) | **`PASS` (`EXIT=0`, executáveis e chave Uninstall removidos, `%LOCALAPPDATA%\IGNITE` preservado)** |
| **Evidências gravadas** | `reports/compat_audit_host_win11_amd.json` | `reports/clean_vm_sandbox/CLEAN_VM_SUMMARY.json`, `compat_audit_clean_vm_sandbox.json`, `install.log`, `upgrade.log`, `uninstall.log`, `harness_transcript.txt` |

---

## 3. Cobertura da Matriz Determinística (`CompatibilityMatrixTests.cs` — `13/13` testes PASS, `18` perfis)

Validados em xUnit (`148/148` total):
- Windows 11 Home/Pro x64 (AMD Desktop, Intel Híbrido P+E + Multi-GPU Intel+NVIDIA + DPI 150% + 2 monitores) → **PASS**
- Windows 11 Enterprise x64 com GPO/MDM ativo (`PolicyManaged=true` bloqueia escrita em CPU/Parking/Serviços) → **PASS**
- Windows 10 Enterprise LTSC 2021 (Build `19044`) → **PASS** (P1 suportado)
- Windows 10 comum (Home/Pro Build `19045`) → **PASS** (`Win10ConsumerUnsupported`, escrita bloqueada)
- Windows Server 2022 (`20348`) e Windows Server 2025 (`26100`) → **PASS** (`WindowsServerUnsupported`, escrita bloqueada)
- Windows 32 bits (`X86`), Wine, Windows 8.1 (`9600`), SO desconhecido (`0`) → **PASS** (fail-closed, escrita bloqueada)
- Windows 11 ARM64 (`26100`) → **PASS** (`Win11Arm64`, escrita x64 bloqueada)
- Notebook na bateria (`HasBattery=true`, `IsOnBattery=true`) → **PASS** (bloqueia CA Boost, Parking e desativação de Hibernação)
- Windows Sandbox / VM sem sensores físicos (`4 GB RAM`, `Basic Display`) → **PASS** (degradação graciosa para `N/D`)
- Workstation >64 lógicos (`192T / 4 grupos`), somente HDD (`Wear=N/D`) e DPI `200%` / 3 monitores → **PASS**

---

## 4. Pendências Físicas Remanescentes (Transparência)

Permanece pendente apenas teste em **equipamentos físicos externos** não conectados a esta estação de desenvolvimento:
- Equipamento físico Intel (híbrido P+E) e GPU física NVIDIA dedicada;
- Notebook físico em transição real AC ↔ Bateria e `sleep/resume`;
- Instalação física em Windows 10 Enterprise LTSC 2021 e hardware Windows 11 ARM64 nativo.
