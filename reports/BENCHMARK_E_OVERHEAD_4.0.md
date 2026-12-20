# IGNITE 4.0 — RELATÓRIO DE DESEMPENHO, OVERHEAD E BENCHMARK

- **Host medido**: Windows 11 Pro Build `26300` x64 | AMD Ryzen 5 2600 (6C/12T) | AMD Radeon RX 6650 XT (8 GB VRAM) | 23,95 GB RAM
- **Binário testado**: `artifacts/publish/win-x64/IGNITE.exe` (self-contained .NET 10.0.16, Release `-warnaserror`, pós-auditoria)
- **Evidência bruta**: `reports/idle_bench_4.0.txt`

---

## 1. Comparativo Real Medido — IGNITE 3.1 vs IGNITE 4.0

| Cenário | IGNITE 3.1 (Baseline) | IGNITE 4.0 — Rodada 1 | IGNITE 4.0 — Rodada 2 | Meta 4.0 | Status |
|---|---|---|---|---|---|
| **UI Aberta — CPU média (15s)** | `0,66%` | `0,95%` | `0,97%` | `<= 2,0%` | **PASS** |
| **UI Aberta — Working Set** | `218,3 MB` | **`78,2 MB`** | **`77,0 MB`** | `<= 150 MB` | **PASS (-64,7%)** |
| **UI Aberta — Private Bytes** | `159,8 MB` | `157,7 MB` | `155,1 MB` | Informativo | **OK** |
| **Modo Bandeja — CPU média (10s)** | N/A (sem bandeja) | **`0,05%`** | **`0,01%`** | `<= 0,5%` | **PASS (10× abaixo da meta)** |
| **Modo Bandeja — Working Set** | N/A | **`40,4 MB`** | **`42,3 MB`** | `<= 60 MB` (WS) | **PASS** |
| **Modo Bandeja — Private Bytes** | N/A | `152,6 MB` | `151,4 MB` | `<= 60 MB` (Agente dedicado) | **PARCIAL** *(WPF CLR em processo único; requereria executável headless separado para reduzir Private abaixo de 60 MB)* |
| **Threads / Handles** | `23` / `1890` | `24` / `1927` | `24` / `1927` | Estável (sem vazamento) | **PASS** |

---

## 2. Motivos Técnicos da Redução de Memória e CPU
1. **Bandeja Win32 pura (`Shell_NotifyIconW`)**: eliminou totalmente a dependência de `System.Windows.Forms` / `System.Drawing.Common` (~20 MB economizados).
2. **Coleta adaptativa compartilhada (`AdaptiveMonitorService`)**: buffer circular único de 60s alimenta `F01`, `F21`, mini-header e HUD sem threads duplicadas; cadência pesada de processos reduzida e pausável a `0,01–0,05%` CPU em segundo plano.
3. **Compactação ativa de Working Set (`EmptyWorkingSet` + `GC.Collect` compactante)** ao minimizar para a bandeja (`App.TrimWorkingSetSafe`).

---

## 3. Benchmarks de Jogos (Protocolo A/B/C/D com PresentMon)
- **Motor determinístico de métricas (`Ignite40Contracts.CalculateFramesV4` + `PresentMonCsvParser` + `PresentMonLiveCaptureService`)**: **PASS** (testado com precisão em `CoreAndBenchmarkUnitTests`, `Ignite40ContractsAndLedgerTests` e `Ignite40RealWindowsExecutionTests`, incluindo separação Presented vs Displayed e flag `Preliminary = N < 1000`).
- **Coleta ao vivo em ≥ 5 pares de jogos reais (AC22 / AC83b)**: **`BLOCKED`** — ambiente de engenharia sem biblioteca de jogos instalada. Nenhum FPS de jogo foi fabricado ou simulado.
- **Procedimento reproduzível**: instalar `PresentMon.exe` oficial em `tools\PresentMon.exe` ou `C:\Program Files\Intel\PresentMon\`, selecionar processo alvo em `Gaming -> FPS e HUD (F22)` ou importar CSVs nas condições A/B/C/D em `Gaming -> Benchmark (F15)`.
