# PLAN_5.5.md — Plano Incremental de Engenharia IGNITE 5.5

**Data**: 2026-12-18  
**Branch ativa**: `main` (baseline 5.1 preservado em `backup/ignite-5.1-pre-5.5` / `2584810`, 4.0 em `backup/ignite-4.0-pre-5.1` / `f6e37f6`)  
**Alvo**: `IGNITE 5.5.0-dev` (C# / `.NET 10.0.405 LTS` / WPF MVVM + `Ignite.AdminBroker` + SQLite WAL)  
**Precedência normativa**: `IGNITE_PROMPT_INICIAL_v5.5.md` > `MASTER_PROMPT_IGNITE_5.5.md` > `docs/08–15` > `docs/01–05` > `catalog/*.json` (212 AC + 15 critérios complementares `UX-PROGRESS-01..06`, `DEB-SAFE-01..06`, `TOOL-01..03` = 227 itens rastreados).

---

## 1. Diferenciação Real (`IGNITE 5.1` atual vs `IGNITE 5.5` alvo)

| Domínio | Estado Real em 5.1 (`2584810`) | Delta Obrigatório em 5.5 |
|---|---|---|
| **Saúde do PC (`F26`–`F30`)** | Implementado, auditado (19/19) e testado (`73/73` xUnit) | Preservar integralmente; integrar ao novo `OperationOrchestrator` para feedback `<= 100 ms` e transparência real |
| **Navegação & UI (`AC207–AC209`)** | 10 áreas + Configurações (30 módulos), ícones vetoriais próprios | 11 áreas + Configurações (32 módulos: `+Rede F31`, `+Gaming > Jogos F32`, `+Drivers > Fontes DR06`), **Lucide Icons v0.475.0 (ISC)** locais em WPF `StreamGeometry` (`hard-drive-download`, `gamepad-2`, `network`, etc.) e painel PT-BR `"O que faz"` (`catalog/function_help.json`) |
| **Fluidez UI & Transparência (`UX-PROGRESS-01..06`)** | Operações diretas no ViewModel; refresh de conflitos a cada 2s (~3,4% CPU idle) | `OperationOrchestrator` único com `IProgress<OperationProgressSnapshot>`, transição imediata `"Preparando..."` (`p95 <= 100 ms`), cancelamento cooperativo seguro, painel de progresso integrado (4 temas, reduced motion) e debounce do refresh de conflitos |
| **Debloat Serviços Opcionais (`DEB-SAFE-01..06`)** | `F07` Checklist + `F08` somente leitura | Novo `OptionalServicesDebloatService` via Win32 SCM (`QueryServiceConfigW`/`QueryServiceConfig2W`/`EnumDependentServicesW`/`ChangeServiceConfigW`) com preset conservador `"Recomendado — serviços opcionais do Windows"`, snapshot por campo, CAS rollback e 0 inventados se inelegíveis |
| **CPU Boost Nativo (`AC177–AC185`)** | `F20` listava links externos (Ryzen Master, Intel XTU, Adrenalin) | **Remoção literal** de `tuning.official.handoff` e links externos; novo `NativeCpuBoostService` via `PowrProf.dll` (Equilibrado / Adaptativo CA / Máximo CA, clone único composto com Estacionamento `CP01`, watchdog AC/DC/WHEA, CAS rollback) |
| **Drivers Independentes (`AC186–AC197`)** | SetupAPI offline + WUA opcional | Novo `IndependentDriverCatalogService` com 3 caminhos separados: Catálogo IGNITE assinado (`"Não configurado"` sem feed público), Importação local INF/CAT (`WinVerifyTrust` + `PnPUtil` sem force/reboot + `DiRollbackDriver`), e WUA opcional |
| **Métricas Sincronizadas (`AC198–AC206`)** | `AdaptiveMonitorService` sem sequência/TTL; disco misturava ocupação C: com atividade | `NativePdhDiskAndCpuReader` (`PdhAddEnglishCounterW` + `IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS`), `TelemetryFrame` imutável com `Epoch/Seq/MonotonicMs`, `Channel(1, DropOldest)` latest-wins, separação estrita **"Disco ativo (%)"** vs **"Armazenamento C: ocupado"** e telemetria de SLO (`p95 age`, `p95 render`) em `F24` |
| **Rede & IGNITE DNS (`F31`, `AC153–AC164`)** | Apenas `F14` ping simples | Novo `NetworkDnsService` (`GetInterfaceDnsSettings`/`SetInterfaceDnsSettings` build `>= 19041` + fallback CIM preservando DHCP/estático por família), benchmark UDP DNS direto RFC 1035 (`>= 12` queries intercaladas, `>= 95%`), gate VPN/MDM/NRPT/domain/game, CAS rollback + `DnsFlushResolverCache` isolado |
| **Biblioteca & Perfis Jogos (`F32`, `AC165–AC173`)** | `F13` perfis genéricos + `WorkloadRulesService` | Novo `GameLibraryService` (discovery somente leitura Steam/Epic/Xbox + `.exe` manual verificado), perfis persistidos em SQLite (`regra salva != aplicada`, auto-ativação OFF), reuso de `gaming.rules.apply` (`Normal`/`AboveNormal` + `BelowNormal`), proteção `Jogo + LIVE` |

---

## 2. Inventário Real de Ferramentas & Skills (`TOOL-01..03`)

| Ferramenta / Skill | Origem / Versão Verificada | Status Real | Finalidade no IGNITE 5.5 |
|---|---|---|---|
| `.NET SDK` | Oficial Microsoft `10.0.405` LTS | **INSTALADA / VERIFICADA** | Build Release `-warnaserror`, xUnit, Publish x64 self-contained |
| `Python` | Oficial `3.13.17` | **INSTALADA / VERIFICADA** | Execução de `validation/run_55.py` (152 validações sintéticas PASS) |
| `Inno Setup` | `6.7.3` (`%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe`) | **INSTALADA / VERIFICADA** | Geração do instalador `IGNITE_Setup_x64.exe` (`5.5.0.0`) |
| `WPR` | Windows inbox `C:\WINDOWS\system32\wpr.exe` | **JÁ PRESENTE** | Capturas limitadas ETW/WPR sob demanda (`F24`) |
| `RTK (Rust Token Killer)` | WinGet `rtk 1.2.0` | **INSTALADA / VERIFICADA** | Disponível localmente para compressão de saídas CLI |
| `ignite-release-gate` | Kit `.agents/skills/ignite-release-gate/SKILL.md` | **JÁ PRESENTE** | Checklist obrigatório de release e gates de segurança |
| `emil-design-eng`, `design-taste-frontend`, `impeccable`, `animate`, `animation-performance`, `caveman`, `lean-build`, `verify-and-stop` | `C:\Users\Admin\.agents\skills\*` | **JÁ PRESENTES** | Diretrizes de UI, microinterações 120–180ms, performance de animação e rigor de verificação |
| `Lucide Icons` | ISC (`v0.475.0` subset convertido em XAML local) | **INTEGRAÇÃO LOCAL PINADA** | Geometrias WPF em `Themes/Icons.xaml` (zero CDN, licença registrada no SBOM) |
| `dotnet-counters`, `dotnet-trace`, `SignTool`, `Ponytail`, `Graphify`, `FlaUI` | Externas | **INDISPONÍVEL / NÃO INSTALADA** | Registradas honestamente; profiling via `Stopwatch`/ETW/process counters nativos; assinatura marcada `BLOCKED` sem certificado comercial |

---

## 3. Fases de Execução e Checkpoints

- **Fase 1**: `Ignite55Contracts.cs`, `OperationOrchestrator.cs`, `FunctionHelpCatalog.cs`, `NavigationRegistry.cs` (11 áreas / 32 módulos), `NativePdhDiskAndCpuReader.cs`, `AdaptiveMonitorService.cs` (Channel latest-wins + SLOs), `RecoveryJournalStore.cs` (3 novas tabelas 5.5).
- **Fase 2**: `NativeCpuBoostService.cs` + limpeza `TuningCenterService.cs`, `IndependentDriverCatalogService.cs` + `DriverCenterService.cs`, `NetworkDnsService.cs`, `GameLibraryService.cs`, `OptionalServicesDebloatService.cs`, `AdminBroker` v5.5 (`27` ops tipadas).
- **Fase 3**: `Themes/Icons.xaml` (Lucide v0.475.0), painel integrado de progresso (`OperationOrchestrator`), ajuda contextual `"O que faz"`, telas `F01`, `F07` (preset serviços), `F19/DR06`, `F20`, `F24`, `F31`, `F32`, `SplashWindow`, debounce de conflitos e remoção total de rotas aposentadas.
- **Fase 4**: Testes Unit/Integration/Security/Fault-Injection 5.5 (`AC153–AC212`, `UX-PROGRESS-01..06`, `DEB-SAFE-01..06`, `TOOL-01..03`), Auditoria Independente via subagente `research`, correção 100% P0/P1 + reteste, benchmarks reais (`--idle-bench` + `--ui-latency-bench`), capturas 4 temas (`--render-audit`), build Release x64, Inno Setup `5.5.0.0`, SBOM, SHA-256, `ENTREGA_COMPLETA.zip` validado em pasta limpa e tag `v5.5.0-ignite-dev`.
