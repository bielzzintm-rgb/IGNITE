# IGNITE 5.5 — Relatório de Auditoria Independente e Remediação

- **Versão auditada**: `5.5.0-dev` (commit pós-remediação sobre baseline 5.1 `2584810`)
- **Escopo**: Auditoria independente de código-fonte, segurança IPC/Privilégios, P/Invoke Win32, integridade SQLite, concorrência de telemetria e verificação visual/runtime (`--render-audit` + `--idle-bench`)
- **Subagente auditor independente**: `research` (`Independent Security & Code Auditor 5.5`, conversa `a20beae4-2464-4a7a-a8a8-9a73891f99c6`)
- **Status pós-remediação**: **18/18 achados da auditoria estática/segurança corrigidos e verificados** (`0 P0`, `0 P1`, `0 P2` abertos) + **5/5 achados da inspeção visual/runtime corrigidos**; **111/111 testes xUnit PASS**, `0` warnings sob `-warnaserror`, `0` CVEs NuGet, `FORBIDDEN_DRIVERS=0`.

---

## 1. Achados Críticos (P0) — 5/5 Remediados

| ID | Módulo | Problema Identificado pelo Auditor | Remediação Aplicada e Verificada |
|---|---|---|---|
| **P0-1** | `IndependentDriverCatalogService.cs` | O arquivo `.inf` não era vinculado criptograficamente ao catálogo `.cat` (bastava o `.cat` ser válido de outro driver), e o parser de `Class=`/`Hardware ID` ignorava seções `[Version]`/`[Strings]`/`ClassGuid`. | Implementado vínculo criptográfico via `CryptCATAdminCalcHashFromFileHandle2` + `WinVerifyTrust(WTD_CHOICE_CATALOG)` com `CATALOG_INFO`/`WINTRUST_CATALOG_INFO` (verificando o hash do `.inf` dentro do `.cat` assinado), parser estrito de seções `[Version]`/`[Strings]`/`[Manufacturer]` e bloqueio de classes críticas por `Class` **e** `ClassGuid`. Coberto em `Ignite55AdversarialSecurityTests`. |
| **P0-2** | `BrokerRequestValidator.cs` e `BrokerActionDispatcher.cs` | O `AdminBroker` confiava em flags booleanas vindas do chamador em `drivers.package.install`, ignorava validação de parâmetros 5.5 durante `DryRun` e deixava rotas 5.5 inconsistentes. | Validação de parâmetros 5.5 (`power.profile.*`, `network.dns.*`, `drivers.package.install`, `debloat.services.recommended.apply`) executada **antes** de `DryRun`. Todos os handlers revalidam elegibilidade, políticas, conflito jogo/live e confiança criptográfica no lado do servidor, ignorando booleanos fornecidos pelo cliente. |
| **P0-3** | `OptionalServicesDebloatService.cs` e `BrokerActionDispatcher.cs` | `DelayedAutoStart` era lido mas nunca gravado/restaurado via `ChangeServiceConfig2W`, e o `AdminBroker` aceitava mutações sem reexecutar a matriz de elegibilidade/dependências. | Adicionado P/Invoke `ChangeServiceConfig2W(SERVICE_CONFIG_DELAYED_AUTO_START_INFO)` na aplicação e reversão CAS; extraída `EvaluateSingleServiceEligibility` compartilhada e executada no Broker; verificação de readback exige `State == "Verified"` e checagem de `DelayedAutoStart`; `DependentServices` agora descartados corretamente (`Dispose()`). |
| **P0-4** | `NativeCpuBoostService.cs` e `BrokerActionDispatcher.cs` | Na 2ª aplicação consecutiva de CPU Boost, o baseline OEM corrompia-se pelo plano clonado, um clone deletado externamente travava novas aplicações, `BalancedOem` rotulava a ação incorretamente e havia divergência com o Broker. | Persistido baseline OEM imutável em `cpu_boost_oem_baseline`; validação de existência via `TryReadFriendlyName`; rótulo corrigido para `power.profile.balanced`; roteamento unificado `ExecuteCpuBoost55` no Broker com readback completo AC/DC/EPP. |
| **P0-5** | `NetworkDnsService.cs` | Diferença de espaços em CSV (`"1.1.1.1, 1.0.0.1"` vs `"1.1.1.1,1.0.0.1"`) quebrava o CAS; `"servers": ",,,"` limpava DNS para DHCP; faltava readback pós-aplicação; família sem leitura conhecida caía em DHCP por padrão. | Normalização canônica CSV em escrita, journal e CAS; validação estrita de `1..4` IPs válidos (`IsValidCustomDnsIp`); rastreamento por família (`Ipv4ModeKnown`, `Ipv6ModeKnown`, `ConfiguredIpv4DnsNormalized`, `ConfiguredIpv6DnsNormalized`); readback obrigatório na aplicação e na restauração. |

---

## 2. Achados de Alta Prioridade (P1) — 9/9 Remediados

| ID | Módulo | Problema Identificado | Remediação Aplicada |
|---|---|---|---|
| **P1-1** | `Ignite55Contracts.cs`, `NetworkDnsService.cs` | `IsValidCustomDnsIp` aceitava endereços não-roteáveis/multicast/link-local e `ValidateLocalScopePath` não bloqueava dispositivos reservados (`CON`, `NUL`, `\\?\`) ou caracteres de controle. | Bloqueio explícito de loopback, unspecified, multicast, link-local, RFC1918 reservado impróprio conforme política e nomes reservados Win32/UNC/reparse/traversal. |
| **P1-2** | `OptionalServicesDebloatService.cs` | Resolução do executável do serviço não canonicalizava caminho System32 e não protegia todos os serviços de segurança/servicing/rede críticos. | Canonicalização de `ImagePath` sob `%SystemRoot%\System32` e deny-list imutável de serviços protegidos do Windows. |
| **P1-3** | `NetworkDnsService.cs` | Benchmark UDP/53 não exigia `OPCODE=0`, `TC=0`, `RCODE=0 (NOERROR)` nem `ANCOUNT >= 1`, e usava TXID previsível. | TXID criptográfico via `RandomNumberGenerator`, validação estrita de cabeçalho RFC 1035 (`QR=1`, `OPCODE=0`, `TC=0`, `RCODE=0`, `ANCOUNT>=1`) e consulta intercalada entre provedores. |
| **P1-4** | `OperationOrchestrator.cs` | Operação concorrente rejeitada podia sobrescrever o snapshot ativo ou misturar tokens de cancelamento entre operações simultâneas. | Dicionário thread-safe por `OperationId`, isolamento de snapshots por execução e bloqueio determinístico sem corromper `CanCancelSafely` da operação em curso. |
| **P1-5** | `AdaptiveMonitorService.cs`, `MainViewModel.Ignite55.cs` | `NotifyPowerResume` podia estampar dados pré-resume com época nova; `Dispose()` bloqueava caller com `.Wait(250)`; TTL de 3000 ms não era verificado em todas as trocas de época. | Sincronização de `_epoch++` + reset PDH sob `_captureLock`; encerramento assíncrono em `Dispose()`; gate de TTL `<= 3000 ms` e monotonia de época aplicados em todo frame. |
| **P1-6** | `MainViewModel.Ignite55.cs` | `RefreshNetworkAdaptersAsync` disparava `Dispatcher.InvokeAsync` sem `await`, causando corrida com ações subsequentes; `SaveSelectedGameProfile` bloqueava UI em I/O. | `await` explícito no `Dispatcher.InvokeAsync` e conversão para `SaveSelectedGameProfileAsync` totalmente assíncrono. |
| **P1-7** | `NativePdhDiskAndCpuReader.cs`, `MainViewModel.Ignite55.cs` | PDH rejeitava `PDH_CSTATUS_NEW_DATA (1)` em algumas builds Windows e `MainViewModel` selecionava `PhysicalDisks[0]` em vez do disco físico que hospeda o volume do sistema (`C:`). | Aceitação de `PDH_CSTATUS_VALID_DATA` e `PDH_CSTATUS_NEW_DATA`; seleção do disco físico correspondente ao `Environment.SystemDirectory[..2]` (`C:`). |
| **P1-8** | `GameLibraryService.cs` | Descoberta gravava pasta de instalação em `ExecutablePath` quando havia múltiplos `.exe` e `SaveProfile` aceitava perfil sem executável verificado com hash. | `ExecutablePath` permanece nulo até seleção/verificação explícita do `.exe` (com filtro anti-launcher/anti-cheat e anti-reparse); `SaveProfile` exige executável existente com SHA-256 calculado. |
| **P1-9** | `NetworkDnsService.cs` | Detecção de políticas corporativas não consultava `Dnscache\Parameters\DnsPolicyConfig` (NRPT) nem `NetGetJoinInformation` (domínio AD) nem interfaces modernas (`Wintun`, `WireGuard`, `WARP`, `IF_TYPE_PROP_VIRTUAL=53`). | Implementada inspeção completa de NRPT, ingresso em domínio AD via `NetGetJoinInformation` e lista ampliada de adaptadores VPN/virtuais. |

---

## 3. Achados de Média Prioridade (P2) — 4/4 Remediados

| ID | Módulo | Problema Identificado | Remediação Aplicada |
|---|---|---|---|
| **P2-1** | `FunctionHelpCatalog.cs` | Leitura de `function_help.json` sem limite de tamanho e busca além do diretório do app/repositório. | Limite de 2 MiB na leitura JSON, resolução restrita a `AppContext.BaseDirectory` e raiz verificada do repositório, filtragem de ações aposentadas. |
| **P2-2** | `RecoveryJournalStore.cs` | Novas tabelas 5.5 (`game_profiles`, `dns_change_history`, `service_debloat_snapshots`) não verificavam SHA-256 no `CheckIntegrity()`. | Validação de integridade SHA-256 estendida a todas as novas tabelas 5.5 em `CheckIntegrity()`. |
| **P2-3** | `TuningCenterService.cs`, `NavigationRegistry.cs` | Verificação de remoção literal de ações aposentadas (`tuning.official.handoff`, `drivers.open.official`, Ryzen Master / Intel XTU) em todo código executável e busca. | Confirmada remoção literal do código executável, broker, navegação e pesquisa; testes negativos garantem rejeição explícita. |
| **P2-4** | `BrokerRequestValidator.cs` | Possibilidade de burst de nonces sem limite rígido causar varreduras O(N) frequentes. | Prune determinístico acima de 5.000 nonces e hard cap de 10.000 (`ERR_RATE_LIMIT`). |

---

## 4. Achados Adicionais da Verificação Visual e Runtime (`--render-audit` / `--idle-bench`) — 5/5 Corrigidos

Durante a execução real dos binários publicados em Windows 11 Pro (Build 26300), foram detectados e corrigidos imediatamente 5 defeitos reais:

1. **Empacotamento dos 10 catálogos JSON 5.5 (`Nexcore.Desktop.csproj`)**: `function_help.json`, `dns_presets.json`, `driver_feed_policy.json`, `games_policy.json`, `metrics_policy.json`, `network_policy.json`, `ui_icons.json`, `visual_manifest_55.json`, `driver_manifest_example.json` e `driver_manifest_schema.json` não eram copiados para `artifacts/publish/win-x64/catalog/`. Adicionados ao `.csproj` (`CATALOG_JSON_COUNT=27` verificado).
2. **Rodapé de versão (`MainViewModel.cs:478`)**: Exibia `IGNITE v5.1.0-dev` no rodapé inferior — atualizado para `IGNITE v5.5.0-dev`.
3. **ComboBox de Adaptadores de Rede (`NetworkDnsService.cs`)**: Renderizava `NetworkAdapterInfo { AdapterGuid = ... }` no seletor da tela `F31` — implementado `ToString() => $"{Name} ({Status})"` (`Ethernet (Up)` verificado em `ignite55_08_f31_dns.png`).
4. **Seleção de disco físico `C:` em `RefreshHome` (`MainViewModel.cs:1457`)**: Sobrescrevia o rótulo com `PhysicalDisks[0]` (`D:`) — corrigido para selecionar o disco físico do volume do SO (`Atividade física (C:) • PDH` verificado em `ignite55_01_home_purple.png`).
5. **Paridade jogo/live em Rede/DNS + dreno do canal de telemetria (`MainViewModel.Ignite55.cs`, `MainViewModel.cs`, `AdaptiveMonitorService.cs`)**: Alinhada checagem de conflito com `MaintenanceQueueService.InspectConflicts().GameOrLiveActive`, corrigido timestamp de publicação do snapshot pós-coleta e drenado `SnapshotReader` na UI — reduzindo falsos descartes de `16` para `1–2` em 15s e confirmando `Ethernet (Up)` como elegível em `F31`.

---

## 5. Auditoria de Ferramentas, Skills e Bibliotecas (`TOOL-01..03`)

Classificação estritamente baseada em evidências reais no ambiente Windows 11 Pro x64 (sem declarar ferramentas indisponíveis como instaladas):

| Recurso / Ferramenta | Origem / Licença | Estado Real no Ambiente | Uso Efetivo no IGNITE 5.5 |
|---|---|---|---|
| `.NET 10 SDK` (`10.0.405 LTS`) | Microsoft (MIT) | **Instalado e verificado** | Compilação Release `-warnaserror`, xUnit, publicação `win-x64` self-contained |
| `Inno Setup` (`6.7.3`) | jrsoftware (Inno Setup License) | **Instalado e verificado** | Geração real de `IGNITE_Setup_x64.exe` (`FileVersion=5.5.0.0`) |
| `Python` (`3.13.17`) | PSF | **Instalado e verificado** | Validadores oficiais `validation/run_55.py` (152/152 PASS) e empacotamento |
| `WPR` (`C:\WINDOWS\system32\wpr.exe`) | Windows Inbox | **Instalado e verificado** | Integrado para capturas ETW/WPR limitadas sob demanda (`F24`) |
| `rtk` (`1.2.0` — Rust Token Killer) | Local CLI | **Instalado e verificado** | Economia de contexto em saídas de ferramentas |
| `Lucide Icons` (`v0.475.0`) | ISC License (local em `Themes/Icons.xaml`) | **Integrado localmente (pinado, 0 CDN)** | Todos os ícones de navegação (`hard-drive-download`, `gamepad-2`, `network`, etc.) e ações |
| Skills locais (`emil-design-eng`, `design-taste-frontend`, `impeccable`, `animate`, `animation-performance`, `caveman`, `lean-build`, `verify-and-stop`, `ignite-release-gate`) | Workspace / `.agents/skills/` | **Presentes e seguidas** | Diretrizes visuais, transições 120–180 ms, economia de tokens e gates de release |
| `SignTool` / Certificado Authenticode comercial | Windows SDK / CA Comercial | **INDISPONÍVEL (`BLOCKED`)** | Build marcada honestamente como `5.5.0-dev` não assinada |
| `dotnet-counters`, `dotnet-trace`, `FlaUI` | NuGet / .NET Tools | **Não instalados neste host** | Substituídos por telemetria interna `--idle-bench` e `--render-audit` (documentado sem simulação) |
| `Ponytail`, `Graphify` | Externas não presentes no ambiente | **Não instaladas** | Apenas princípios metodológicos aplicados (simplificação e mapa de dependências) |
| Drivers de kernel (`WinRing0`, `PawnIO`, `LibreHardwareMonitor`) | Terceiros kernel | **PROIBIDOS / AUSENTES (`0` `.sys`)** | Política driver-free estritamente preservada |
