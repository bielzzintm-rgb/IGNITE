# IGNITE 5.5 — Relatório de Testes, Validações e Benchmarks Reais

- **Versão testada**: `IGNITE 5.5.0-dev` (compilação Release `win-x64`, self-contained, `-warnaserror`)
- **Ambiente real de execução**: Microsoft Windows 11 Pro x64 (Build 26300) • AMD Ryzen 5 2600 (6C/12T) • AMD Radeon RX 6650 XT (8 GB VRAM) • 24 GB RAM • SSD NVMe/SATA (`C:` e `D:`) • Fonte CA
- **SDKs e Ferramentas verificadas**: `.NET SDK 10.0.405`, `Inno Setup 6.7.3`, `Python 3.13.17`, `WPR (inbox)`

---

## 1. Resumo Consolidado das Execuções

| Suíte / Verificação | Resultado | Detalhes Reais | Evidência |
|---|---|---|---|
| **Kit Oficial 5.5 (`python validation/run_55.py`)** | **PASS (152/152)** | 112 avaliações sintéticas herdadas + 40 testes 5.5 (validadores estáticos em árvore pura do kit) | Log de validação pura em `scratch/kit_55_inspect` |
| **Compilação Release (`-warnaserror`)** | **PASS** | 11/11 projetos compilados com `0` avisos e `0` erros | `dotnet test` + `dotnet build src/Nexcore.Desktop` |
| **xUnit — `Nexcore.Tests.Unit`** | **PASS (49/49)** | Contratos 3.1/4.0/5.1/5.1.1/5.5, `OperationOrchestrator`, `FunctionHelpCatalog`, `FrameMath`, cofre | 49 aprovados, 0 falhas, 0 ignorados (`831 ms`) |
| **xUnit — `Nexcore.Tests.Integration`** | **PASS (19/19)** | SQLite WAL + integridade SHA-256 (incluindo novas tabelas 5.5), PnP offline, PowrProf, serviços, DNS/jogos | 19 aprovados, 0 falhas, 0 ignorados (`4 s`) |
| **xUnit — `Nexcore.Tests.Security`** | **PASS (43/43)** | Testes adversariais 4.0/5.1/5.5: IPC anti-replay, pre-DryRun validation, INF/CAT tamper, bloqueio Ryzen Master/XTU, DNS malformado, serviços críticos | 43 aprovados, 0 falhas, 0 ignorados (`1 s`) |
| **Total xUnit** | **PASS (111/111)** | **111/111 PASS**, `0 FAIL`, `0 SKIP` após todas as correções de auditoria | `scratch/test_post_audit_55.log` |
| **Auditoria NuGet CVE (diretas + transitivas)** | **PASS (0 CVEs)** | `dotnet list Nexcore.sln package --vulnerable --include-transitive` em todos os 11 projetos | `scratch/cve_55.log` |
| **Política Driver-Free (`*.sys`)** | **PASS (`0` drivers)** | `FORBIDDEN_DRIVERS=0` em `artifacts/publish/win-x64` e no pacote portátil | Verificação direta na publicação |
| **AdminBroker Self-Check (`--self-check`)** | **PASS** | `IGNITE AdminBroker v5.5.0 \| Protocol=1 \| AllowlistedOps=30 \| Mode=TypedVerifiedDispatch` (`EXIT=0`) | Execução real de `Ignite.AdminBroker.exe` |
| **Auditoria Visual (`--render-audit`)** | **PASS (20/20 PNGs)** | 4 temas na Home + 16 módulos-chave (`F20`, `DR06`, `F19`, `F31_DNS`, `F31_DIAG`, `F32`, `F07`, `F24`, `F21`, `F22`, `F26–F29`, `F17`, `F18`) | `reports/screenshots/ignite55_01..20_*.png` |
| **Benchmark Real de Overhead (`--idle-bench`)** | **PASS (2 rodadas)** | Ver seção 2 abaixo (UI idle + segundo plano na bandeja) | `reports/idle_bench_55_run1.txt` e `run2.txt` |
| **Instalação VM Limpa / Upgrade / EICAR / Jogos 5 pares** | **BLOCKED (externo)** | Requer VM Windows limpa, bancada multi-hardware Intel/NVIDIA/ARM64/notebook e 5 pares PresentMon em jogos reais | Ver `TRACEABILITY_5.5.csv` e `RELEASE_EVIDENCE_5.5.md` |

---

## 2. Resultados Reais de Overhead e Latência (`--idle-bench` — 2 Rodadas Independentes)

Executado no binário publicado `artifacts/publish/win-x64/IGNITE.exe --idle-bench` (15s de UI visível ociosa + 10s minimizado em segundo plano na bandeja após trim de Working Set):

| Rodada | Modo | CPU Média | Working Set | Private Bytes | Threads | Handles | Render p95 (meta `<= 250 ms`) | Age p95 (nota abaixo) | Descartes |
|---|---|---|---|---|---|---|---|---|---|
| **Run 1** | UI Ociosa (15s) | **1,76%** | **112,4 MB** | 174,0 MB | 25 | 1959 | **26,3 ms (PASS)** | 1902,9 ms* | **1** |
| **Run 1** | Bandeja / BG (10s) | **0,59%** | **86,4 MB** | 173,4 MB | 25 | 1959 | — | — | — |
| **Run 2** | UI Ociosa (15s) | **2,13%** | **110,3 MB** | 173,6 MB | 26 | 1961 | **29,5 ms (PASS)** | 2068,5 ms* | **2** |
| **Run 2** | Bandeja / BG (10s) | **0,52%** | **79,8 MB** | 171,2 MB | 26 | 1961 | — | — | — |

> **Observação técnica honesta sobre `AgeP95` (`AC204`)**: Em regime estacionário (após abertura da janela), a idade observada por frame na UI é **`0 ms`** (`Snapshot único Seq #5 • idade 0 ms`, capturado em `ignite55_01_home_purple.png`) e o `Render p95` fica em **`2,8–29,5 ms`** (`<= 250 ms` PASS). Entretanto, como o `--idle-bench` de 15s inclui o 1º frame capturado ainda durante o cold-start do WPF (~1,9 s antes da primeira entrega ao Dispatcher) em uma janela curta de ~12 amostras, o percentil 95 (`ceil(0.95 * 12) = 12`) coincide com esse pico inicial. Por rigor de evidência, `AC204` permanece classificado como `BLOCKED` até medição prolongada (>= 5 min) e comparação alinhada com Monitor de Desempenho (`AC205`).

---

## 3. Verificações Reais Observadas em Hardware no Host Windows 11 Pro

- **CPU Boost Nativo (`F20`)**: Detectado `AMD Ryzen 5 2600 Six-Core Processor (6C/12T)`, clock observado `3,74 GHz`, plano ativo `IGNITE Core Parking (CA)`, `Fonte CA conectada`, parâmetros Win32 `PowrProf` (`Min/Max=Sim`, `EPP=N/D`, `Parking=Sim`), zero links para Ryzen Master ou Intel XTU (`ignite55_05_f20.png`).
- **Telemetria Sincronizada (`F01`, `F24`)**: Separação real comprovada entre **`Disco ativo: 0%..45% • Atividade física (C:) • PDH`** (`PhysicalDisk(*) 100 - % Idle Time`) e **`Armazenamento C: ocupado: 92% (36,7 GB livres de 446 GB)`** (`GetDiskFreeSpaceEx`), além de temperatura real da GPU AMD RX 6650 XT (`61,0 °C` via `ADL2` Overdrive 8) e contagem real de processos (`169 observados na janela`).
- **Fontes Independentes de Drivers (`DR06`)**: Inventário PnP offline funcional (`219 dispositivos presentes OK`, `0 ausentes Código 28`), 3 caminhos separados (Catálogo IGNITE curado "Não configurado", Importação local INF/CAT "Disponível (offline)", WUA opcional sem reativação automática) (`ignite55_06_dr06.png`).
- **Rede & IGNITE DNS (`F31`)**: `43` interfaces inspecionadas, `1` adaptador físico elegível (`Ethernet (Up, 1000 Mbps)` • `IPv4: Automático (DHCP)` • `IPv6: Automático`), adaptadores virtuais/VPN bloqueados automaticamente (`ignite55_08_f31_dns.png`).
- **Biblioteca Local de Jogos (`F32`)**: `8` jogos reais descobertos localmente via Steam (`BAPBAP`, `Brawlhalla`, `Counter-Strike 2` marcado automaticamente como `Observação (anti-cheat — sem mutação no jogo)`, `GeoGuessr`, `GTA San Andreas`, `Left 4 Dead 2`, etc.) sem varredura completa de disco (`ignite55_10_f32.png`).
- **Preset Conservador de Serviços (`F07`)**: `5/5` serviços opcionais reais inspecionados via Win32 SCM (`RetailDemo`, `MapsBroker`, `RemoteRegistry`, `WalletService`, `Fax`), reportando honestamente `0 serviço(s) opcional(is) elegível(is) nesta máquina` porque todos já estavam em estado seguro (`Desativado`/`Manual`) (`ignite55_11_f07.png`).
