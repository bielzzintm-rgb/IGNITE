# PERFORMANCE_AND_COMPATIBILITY_REPORT.md — Desempenho e Compatibilidade

- **Data (UTC)**: 2026-12-17
- **Hardware de Referência Testado**: AMD Ryzen 5 2600 (6C/12T) | AMD Radeon RX 6650 XT (Driver `32.0.21045.29003`) | 23,95 GB RAM | Windows 11 Pro Build `26300` (x64)

## 1. Medições Reais de Overhead do NEXCORE

| Métrica | Meta (`docs/07_BENCHMARK.md`) | Medição Real (`NEXCORE.exe --smoke-test`) | Estado |
|---|---|---|---|
| Working Set UI WPF (publicação self-contained) | `< 150 MB` | **28,30 MB** (Private: **8,19 MB**) | **PASS** |
| Saída limpa sem exceções | Exit `0` | `NEXCORE_EXIT=0` (duração total 8,39 s incluindo janela ativa de 2,5 s + coleta inicial) | **PASS** |
| Sobrecarga de monitoramento em segundo plano (10 min repouso + jogo A/B/C/D) | CPU `< 0,5%`, `< 40 MB` agente | Não executado em sessão de jogo de 120 s x 5 repetições | **NOT RUN / BLOCKED** (requer jogo/cena offline e PresentMon em hardware multi-coorte) |

> Nota de transparência: nenhum resultado de FPS em jogos reais ou benchmark de coortes foi fabricado. As fórmulas determinísticas (`FrameStatistics` e `PresentMonCsvParser`) foram provadas por testes unitários e fixtures Python/C#.

## 2. Matriz de Compatibilidade

| Plataforma / Cenário | Estado | Evidência / Observação |
|---|---|---|
| Windows 11 Pro x64 (Build `26300`, AMD CPU + AMD GPU) | **PASS (Read-Only + Execução Real)** | Build Release, 14/14 testes xUnit, coleta real de CPU/GPU/VRAM/RAM/Disco/PowerPlans/Serviços/Apps/Registro, smoke test `NEXCORE.exe` |
| Windows 11 Home / Enterprise x64 (VM limpa) | **BLOCKED** | VM isolada não provisionada localmente |
| Windows 11 ARM64 | **NOT RUN / BLOCKED** | Hardware ARM64 ausente; publicação restrita a `win-x64` conforme protocolo Seção 14 |
| Windows 10 LTSC/Enterprise em suporte | **NOT RUN / BLOCKED** | Ambiente dedicado ausente |
| Sensores ausentes / Política Driver-Free (HVCI) | **PASS** | Temperatura CPU/GPU retorna `MetricQuality.Unavailable` (`N/D`), nunca `0` fictício; zero drivers de kernel |
| Conflitos externos (Quick CPU / ISLC / RTSS) | **PASS (Detecção + Compare-and-Swap)** | Detecção ativa em `ProcessMonitorProvider.DetectConflictingOptimizers()` e recusa de sobrescrita externa validada em `CoreAndBenchmarkUnitTests` |
