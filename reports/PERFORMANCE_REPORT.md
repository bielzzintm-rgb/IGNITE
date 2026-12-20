# IGNITE 3.1 — Relatório de Desempenho e Overhead

**Data:** 2026-12-18  
**Ambiente:** Windows 11 Pro Build `26300` x64 | AMD Ryzen 5 2600 (6C/12T) | AMD Radeon RX 6650 XT (8 GB VRAM) | 23,95 GB RAM  
**Binário avaliado:** `artifacts/publish/win-x64/IGNITE.exe` (`3.1.0-dev`, self-contained `.NET 10.0.16` `win-x64`, driver-free)

## 1. Medição Real de Overhead em Primeiro Plano (15s Idle Bench)

Comando executado diretamente sobre o executável publicado: `IGNITE.exe --idle-bench` (4s de estabilização + 15s de medição contínua com telemetria nativa ativa: `Win32.GetSystemTimes`, `GlobalMemoryStatusEx`, `PDH GPU Engine`, `GetLogicalProcessorInformationEx` + `GetSystemCpuSetInformation`, e varredura de processos em passagem única):

| Métrica | NEXCORE 2.2 (Anterior) | IGNITE 3.1 (Atual) | Evolução | Evidência |
|---|---|---|---|---|
| **CPU médio (15s primeiro plano)** | `1,60%` | **`0,66%`** | **-58,8%** | `reports/ignite31_idle_bench.txt` |
| **Working Set (RAM)** | `215,6 MB` | `218,3 MB` | `+1,2%` | `reports/ignite31_idle_bench.txt` |
| **Memória Privada (Private Bytes)** | `159,1 MB` | `159,8 MB` | `+0,4%` | `reports/ignite31_idle_bench.txt` |
| **Threads / Handles** | `26 / 1890` | `25 / 1924` | Estável | `reports/ignite31_idle_bench.txt` |
| **Código de saída** | `0` | **`0`** | Limpo | `IDLE_BENCH_EXIT=0` |

### Otimizações Implementadas na v3.1
1. **Varredura de processos em passagem única (`ProcessMonitorProvider.CaptureProcessSweep`)**: reduziu de 3 enumerações separadas de `Process.GetProcesses()` por tick pesado para **1 única passagem**, coletando simultaneamente top processos, `ProcessWindowCounts` (AC61), otimizadores concorrentes e aplicativos de transmissão (OBS/TikTok/Discord/Navegadores) — responsável pela redução de **58,8%** no consumo de CPU.
2. **Coleta adaptativa**: quando a janela é minimizada (`MainViewModel.OnWindowStateChanged`), o `AdaptiveMonitorService` reduz automaticamente a cadência para `10.000 ms` e suspende varreduras pesadas.
3. **Leitura nativa de GPU via `pdh.dll` (`NativePdhGpuReader`)**: evita o pico de ~100 MB de alocação por amostra do `PerformanceCounterCategory.ReadCategory()`.

### Limitação Documentada (Honestidade AC22 / AC33)
- O Working Set de um aplicativo desktop WPF self-contained com runtime `.NET 10` embutido permanece em `218,3 MB` (`159,8 MB` privado), acima da meta aspiracional de `<150 MB` (`KI-006`).

## 2. Benchmarks de Jogos Pareados A/B/C/D (AC16, AC32, AC75)
- **Status:** `BLOCKED` (sem coleta física de ≥5 pares em Valorant + jogo GPU-bound + TikTok LIVE Studio/OBS neste ambiente).
- **Motor matemático e parser:** **PASS** — `FrameStatistics` validado em `7/7` testes Python (`validation/test_frame_math.py`), referência C# (`reference/FrameMath/FrameMath.csproj`), e `CoreAndBenchmarkUnitTests` (xUnit); parser PresentMon v1/v2 validado com rejeição de swapchain misto e perda ETW (`AC31`).
- **Nenhum FPS, 1% Low ou ganho foi fabricado.**
