# Curadoria técnica 4.0
98 entradas herdadas e 28 consultadas nesta revisão. Licenças, versões, assinaturas, redistribuição e compatibilidade a auditar no repo real. Fórum/issue serve de hipótese, não evidência de ganho.

- S99: [PresentMon console e análise ETW](https://github.com/GameTechDev/PresentMon) — primária.
- S100: [PresentMon SDK Service API2](https://github.com/GameTechDev/PresentMon/blob/main/README-Service.md) — primária.
- S101: [ADLX GPU Tuning](https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/gpu-tuning/) — primária.
- S102: [ADLX AutoTuning capability](https://gpuopen.com/manuals/adlx/adlx-sdk-references/adlx-interfaces/gpu-tuning/iadlxgpuautotuning/) — primária.
- S103: [AMD Ryzen Master Monitoring SDK read-only](https://www.amd.com/en/developer/ryzen-master-monitoring-sdk.html) — primária.
- S104: [ADLX SDK](https://gpuopen.com/adlx/) — primária.
- S105: [NVIDIA NVML reference](https://docs.nvidia.com/deploy/nvml-api/latest/nvml-api-reference.html) — primária.
- S106: [Intel IGCL](https://github.com/intel/drivers.gpu.control-library) — primária.
- S107: [WUA install](https://learn.microsoft.com/en-us/windows/win32/api/wuapi/nn-wuapi-iupdateinstaller) — primária.
- S108: [WUA search download install](https://learn.microsoft.com/en-us/windows/win32/wua_sdk/searching--downloading--and-installing-updates) — primária.
- S109: [Task Scheduler ILogonTrigger](https://learn.microsoft.com/en-us/windows/win32/api/taskschd/nn-taskschd-iLogontrigger) — primária.
- S110: [Task Scheduler LogonType](https://learn.microsoft.com/en-us/windows/win32/taskschd/principal-logontype) — primária.
- S111: [GitHub API latest releases](https://docs.github.com/en/rest/releases/releases) — primária.
- S112: [GitHub API release assets](https://docs.github.com/en/rest/releases/assets) — primária.
- S113: [Velopack update sources](https://docs.velopack.io/integrating/update-sources) — primária alternativa.
- S114: [BITS](https://learn.microsoft.com/en-us/windows/win32/bits/background-intelligent-transfer-service-portal) — primária.
- S115: [WinVerifyTrust](https://learn.microsoft.com/en-us/windows/desktop/api/wintrust/nf-wintrust-winverifytrust) — primária.
- S116: [Microsoft WPR](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/introduction-to-wpr) — primária.
- S117: [TraceEvent .NET](https://github.com/microsoft/perfview/blob/main/documentation/TraceEvent/TraceEventLibrary.md) — primária.
- S118: [Quality of Service](https://learn.microsoft.com/en-us/windows/win32/procthread/quality-of-service) — primária.
- S119: [SetPriorityClass](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setpriorityclass) — primária.
- S120: [timeBeginPeriod](https://learn.microsoft.com/en-us/windows/win32/api/timeapi/nf-timeapi-timebeginperiod) — primária.
- S121: [OBS websocket outputs](https://github.com/obsproject/obs-websocket/blob/master/src/requesthandler/RequestHandler_Outputs.cpp) — primária.
- S122: [Process Lasso documentação](https://bitsum.com/apps/process-lasso/docs/getting-started/setup-guide/) — referência produto, não prova de FPS.
- S123: [CapFrameX issue #386 métrica displayed/presented](https://github.com/CXWorld/CapFrameX/issues/386) — issue técnica.
- S124: [PresentMon issue #449 integração CLI e LHM](https://github.com/GameTechDev/PresentMon/issues/449) — issue técnica.
- S125: [Blur Busters fórum timer](https://forums.blurbusters.com/viewtopic.php?start=10&t=882) — anedótico, não recomendação.
- S126: [RyzenAdj APU/mobile](https://github.com/flygoat/ryzenadj) — avaliado e rejeitado.

Decisão: PresentMon externo para FPS, ADLX piloto GPU AMD, Ryzen Master Monitoring somente leitura, NVML/IGCL leitura primeiro, WUA operações oficiais selecionadas, BITS + Inno/GitHub signed feed, TraceEvent/WPR sob demanda; rejeitar RyzenAdj no desktop e drivers genéricos vulneráveis. Não executar projetos de terceiros sem pin/revisão.
