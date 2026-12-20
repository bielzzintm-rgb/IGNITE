# Curadoria e fontes

Consulta documental 17/12/2026. Fonte consultada não equivale a código revisado ou integração testada. Links candidatos devem ser abertos e fixados em tag/commit pelo agente.

| ID | Fonte | Estado |
|---|---|---|
| S01 | [Microsoft: .NET no Windows](https://learn.microsoft.com/dotnet/core/install/windows) | verificada nesta pesquisa |
| S02 | [Microsoft: Registry functions](https://learn.microsoft.com/en-us/windows/desktop/SysInfo/registry-functions) | verificada nesta pesquisa |
| S03 | [Microsoft: registry security](https://learn.microsoft.com/en-us/windows/desktop/SysInfo/registry-key-security-and-access-rights) | verificada nesta pesquisa |
| S04 | [Microsoft: MMCSS](https://learn.microsoft.com/en-us/windows/desktop/ProcThread/multimedia-class-scheduler-service) | verificada nesta pesquisa |
| S05 | [Microsoft: audit policy](https://learn.microsoft.com/en-us/windows-server/identity/ad-ds/plan/security-best-practices/advanced-audit-policy-configuration) | verificada nesta pesquisa |
| S06 | [Microsoft: processor power](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configure-processor-power-management-options) | verificada nesta pesquisa |
| S07 | [Microsoft: memory metrics](https://learn.microsoft.com/windows/win32/memory/memory-performance-information) | verificada nesta pesquisa |
| S08 | [Microsoft: WPR diagnosis](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/recording-for-basic-system-diagnosis) | verificada nesta pesquisa |
| S09 | [Microsoft: AppX removal](https://learn.microsoft.com/powershell/module/appx/remove-appxpackage) | verificada nesta pesquisa |
| S10 | [Microsoft: WinGet uninstall](https://learn.microsoft.com/en-us/windows/package-manager/winget/uninstall) | verificada nesta pesquisa |
| S11 | [Microsoft: diagnostic data](https://learn.microsoft.com/windows/privacy/configure-windows-diagnostic-data-in-your-organization) | verificada nesta pesquisa |
| S12 | [Microsoft: client area animation](https://learn.microsoft.com/en-us/windows/win32/winauto/client-area-animation) | verificada nesta pesquisa |
| S13 | [Google Antigravity rules](https://antigravity.google/docs/rules/) | verificada nesta pesquisa |
| S14 | [Google Antigravity skills](https://antigravity.google/docs/skills/) | verificada nesta pesquisa |
| S15 | [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | repositório consultado; driver e licença por versão pendentes |
| S16 | [Win11Debloat](https://github.com/Raphire/Win11Debloat) | repositório consultado; revisão por ação pendente |
| S17 | [WinUtil](https://github.com/ChrisTitusTech/winutil) | repositório consultado; revisão por ação pendente |
| S18 | [Sophia Script](https://github.com/farag2/Sophia-Script-for-Windows) | candidato; revisão por versão pendente |
| S19 | [PresentMon](https://github.com/GameTechDev/PresentMon) | candidato; integração, licença e build pendentes |
| S20 | [TraceEvent / PerfView](https://github.com/microsoft/perfview) | candidato; integração pendente |
| S21 | [CsWin32](https://github.com/microsoft/CsWin32) | candidato; integração pendente |
| S22 | [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | candidato; integração pendente |
| S23 | [NVML](https://developer.nvidia.com/management-library-nvml) | candidato somente leitura; SDK e driver pendentes |
| S24 | [AMD ADLX](https://gpuopen.com/adlx/) | candidato somente leitura; SDK e driver pendentes |
| S25 | [Microsoft: CPU topology](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-getlogicalprocessorinformationex) | verificada nesta pesquisa |
| S26 | [Microsoft: process/thread](https://learn.microsoft.com/en-us/windows/win32/procthread/process-and-thread-functions) | verificada nesta pesquisa |
| S27 | [Microsoft: registry notification](https://learn.microsoft.com/en-us/windows/win32/api/winreg/nf-winreg-regnotifychangekeyvalue) | verificada nesta pesquisa |
| S28 | [Microsoft: powercfg](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/powercfg-command-line-options) | candidato; validar operações específicas |
| S29 | [Microsoft: service control manager](https://learn.microsoft.com/en-us/windows/win32/services/service-control-manager) | candidato; validar operações específicas |
| S30 | [Microsoft: WPF overview](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview/) | candidato; validar SDK |
| S31 | [Microsoft: Win32 RegistryKey](https://learn.microsoft.com/en-us/dotnet/api/microsoft.win32.registrykey) | candidato; validar overloads e tipos |
| S32 | [Microsoft: RAMMap](https://learn.microsoft.com/en-us/sysinternals/downloads/rammap) | referência de diagnóstico; não redistribuir sem licença |
| S33 | [Google Antigravity feature overview](https://antigravity.google/docs/features/) | verificada nesta pesquisa |

## Auditoria de dependências
Para cada pacote: versão estável, TFM/RID, licença SPDX e notices, fonte oficial, commit/hash, dependências nativas, assinatura, CVEs/avisos, privilégios, HVCI, tamanho/overhead, plano de fallback e teste. Não usar driver vulnerável ou reduzir proteções para habilitar sensor. SQLite, logging, gráficos, xUnit, FlaUI e instalador são candidatos a resolver no ambiente de build. Comparar repos por operação e evidência, não por estrelas. Quick CPU e ISLC apenas referência funcional; não copiar código proprietário. Não executar instaladores/scripts de referência.

## Fontes adicionais
- S34: [Microsoft: Storage Sense](https://support.microsoft.com/en-us/windows/experience/storage-filemanagement/manage-drive-space-with-storage-sense) — verificada nesta pesquisa
- S35: [Microsoft: reparse points](https://learn.microsoft.com/en-us/windows/win32/fileio/reparse-points) — verificada nesta pesquisa
- S36: [Microsoft: Edge uninstall](https://support.microsoft.com/en-gb/edge/why-can-t-i-uninstall-microsoft-edge) — verificada nesta pesquisa

## Fontes adicionais da revisão
- S37: [Microsoft SmartScreen reputation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)
- S38: [Microsoft code signing options](https://learn.microsoft.com/en-au/windows/apps/package-and-deploy/code-signing-options)
- S39: [Artifact Signing quickstart](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart)
- S40: [Microsoft SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/using-signtool-to-sign-a-file)
- S41: [WACK](https://learn.microsoft.com/en-us/windows/uwp/debug-test-perf/windows-app-certification-kit)
- S42: [Smart App Control](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/code-signing-for-smart-app-control)
- S43: [MSIX signing](https://learn.microsoft.com/en-us/windows/msix/package/sign-msix-package-guide)
- S44: [PresentMon CLI](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md)
- S45: [OBS encoding performance](https://obsproject.com/kb/encoding-performance-troubleshooting)
- S46: [Riot memory integrity](https://support.riotgames.com/en-us/riot/support-tools/enable-memory-integrity/)
- S47: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
- S48: [LHM legacy driver report](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/issues/2104)
- S49: [NuGet audit](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages)
- S50: [dotnet package list](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-package-list)

## Curadoria 3.0 (18/12/2026)
- S51: [CPU Sets API](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemcpusetinformation)
- S52: [CPU Set flags, Group, EfficiencyClass](https://learn.microsoft.com/en-us/windows/desktop/api/winnt/ns-winnt-system_cpu_set_information)
- S53: [CPU topology](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-getlogicalprocessorinformationex)
- S54: [Core parking CPMinCores](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cpmincores)
- S55: [DISM Optional Features](https://learn.microsoft.com/en-us/powershell/module/dism/get-windowsoptionalfeature)
- S56: [Win11Debloat wiki & repository](https://github.com/Raphire/Win11Debloat)
- S57: [WinUtil](https://github.com/ChrisTitusTech/winutil)
- S58: [Sophia Script](https://github.com/farag2/Sophia-Script-for-Windows)
- S59: [PnPUtil reference](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil-command-syntax)
- S60: [SetupAPI and driver version](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/devpkey-device-driverversion)
- S61: [WUA IUpdateSearcher Search](https://learn.microsoft.com/en-us/windows/win32/api/wuapi/nf-wuapi-iupdatesearcher-search)
- S62: [WUA IWindowsDriverUpdate properties](https://learn.microsoft.com/en-us/windows/win32/wua_sdk/iwindowsdriverupdate-properties)
- S63: [Driver package ranking](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/overview-of-the-driver-selection-process)
- S64: [Microsoft recommended and optional drivers](https://support.microsoft.com/en-us/windows/hardware/drivers/automatically-get-recommended-and-updated-hardware-drivers)
- S65: [Driver Store Explorer reference](https://github.com/lostindark/DriverStoreExplorer)
- S66: [Driver Booster user manual (functional comparison)](https://www.iobit.com/product-manuals/db-help/)
- S67: [AMD GPU ADLX tuning warning](https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/gpu-tuning/)
- S68: [AMD Ryzen Master](https://www.amd.com/en/products/software/ryzen-master.html)
- S69: [Intel XTU supported hardware](https://www.intel.com/content/www/us/en/support/articles/000006636/processors.html)
- S70: [NVIDIA App tuning](https://www.nvidia.com/en-gb/software/nvidia-app/release-highlights/)
- S71: [PnPUtil driver management examples](https://learn.microsoft.com/en-us/windows-hardware/drivers/devtest/pnputil-examples)
- S72: [AMD ADLX SDK](https://gpuopen.com/adlx/)
- S73: [SetupAPI device instance properties](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/accessing-device-instance-properties--windows-vista-and-later-)

A consulta documental não valida código externo nem driver. Driver Booster/Quick CPU/Ryzen Master/NVIDIA App são referências ou ferramentas oficiais externas, sem redistribuição. Nenhum vídeo de fórum foi tratado como evidência suficiente.

## Curadoria adicional 3.1
- S74 Quick CPU: configurações de desempenho: https://coderbag.com/product/quickcpu/docs/general-performance-settings
- S75 Power Scheme Management: https://learn.microsoft.com/en-us/windows/win32/power/managing-power-schemes
- S76 MinPerformance: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-minperformance
- S77 MaxPerformance: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-maxperformance
- S78 PerfEnergyPreference: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfenergypreference
- S79 PERFBOOSTMODE: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfboostmode
- S80 CPMaxCores: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cpmaxcores
- S81 CM_PROB_FAILED_INSTALL 28: https://learn.microsoft.com/en-us/windows-hardware/drivers/install/cm-prob-failed-install
- S82 CM_PROB_NOT_CONFIGURED 1: https://learn.microsoft.com/en-us/windows-hardware/drivers/install/cm-prob-not-configured
- S83 CM_Get_DevNode_Status: https://learn.microsoft.com/en-us/windows/desktop/api/cfgmgr32/nf-cfgmgr32-cm_get_devnode_status
- S84 Device Manager problem codes: https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/device-manager-problem-codes
- S85 IWindowsDriverUpdate properties: https://learn.microsoft.com/en-us/windows/win32/wua_sdk/iwindowsdriverupdate-properties
- S86 Process.GetProcesses: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.getprocesses
- S87 TotalProcessorTime: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.totalprocessortime
- S88 Process.StartTime: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.starttime
- S89 WinGet uninstall: https://learn.microsoft.com/en-us/windows/package-manager/winget/uninstall
- S90 Remove-AppxPackage: https://learn.microsoft.com/en-us/powershell/module/appx/remove-appxpackage
- S91 Inbox apps NonRemovable: https://learn.microsoft.com/en-us/troubleshoot/windows-client/shell-experience/modern-inbox-store-apps-troubleshooting-guidance
- S92 Edge non-removable explained: https://support.microsoft.com/pt-br/edge/why-can-t-i-uninstall-microsoft-edge
- S93 Windows DMA EEA Edge removal: https://blogs.windows.com/windows-insider/2023/11/16/previewing-changes-in-windows-to-comply-with-the-digital-markets-act-in-the-european-economic-area/
- S94 WPF SystemParameters.HighContrast: https://learn.microsoft.com/en-us/dotnet/api/system.windows.systemparameters.highcontrast
- S95 MSIX package lifetime: https://learn.microsoft.com/en-us/windows/msix/package/package-lifetime
- S96 Win11Debloat upstream: https://github.com/raphire/win11debloat
- S97 WinUtil upstream: https://github.com/ChrisTitusTech/winutil
- S98 CPMinCores: https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-core-parking-cpmincores

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
