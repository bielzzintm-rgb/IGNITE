# Arquitetura e contratos
## Stack
.NET 10 LTS + WPF; CommunityToolkit.Mvvm candidato; Microsoft.Extensions.DependencyInjection/Logging; SQLite para histórico limitado, JSON para catálogo assinado junto à distribuição; Win32 via CsWin32 ou P/Invoke revisado; ETW opcional; adaptadores SDK específicos sem drivers adicionais por padrão. Testes xUnit, automação UI com FlaUI ou equivalente após avaliação. Não usar Electron. Evitar WebView2 para a interface.

## Projetos
`Ignite.Desktop` (UI, ViewModels, localization); `Ignite.Core` (modelos, regras, planner); `Ignite.Windows` (inventário e adaptadores); `Ignite.Hardware` (providers somente leitura); `Ignite.Monitor` (coleta adaptativa); `Ignite.AdminBroker` (operações tipadas elevadas sob demanda); `Ignite.Recovery` (journal); `Ignite.Benchmark`; `Ignite.Tests.Unit`, `.Integration`, `.UI`, `.Performance`. `net10.0-windows` para projetos Windows, `net10.0` para lógica pura. Usar SDK fixado em global.json, packages.lock.json e restore locked mode após baseline.

## Contratos conceituais
- Capability: supported/unsupported/unknown/managed/permissionDenied/conflict; motivo, provider, build, architecture e evidence.
- Metric<T>: value nullable, unit, UTC timestamp, sample window, provider, quality (valid/stale/unavailable/estimated). Descartar métricas inconsistentes; tratar hotplug, sleep, reset de contador, clock monotônico e overflow.
- ActionDefinition: id, version, module, risk, mode, source IDs, prerequisites, scope, expected state, verify strategy, rollback kind, AC IDs. Catálogo não contém strings de comando.
- Planner: ordenação topológica de dependências, rejeição de ciclos/conflitos, hash de plano, prévia do estado anterior e desejado, expiração e revalidação.
- Action executor: typed handler, cancellation, timeout, idempotência, serialização de escrita, correlation ID, resultado granular. Ações externas podem não ser canceláveis; não fingir cancelamento.
- Snapshot: existência, tipo, valor, scope, SID quando aplicável, versão do provider e fingerprint; persistência atômica antes de mutação. Não registrar segredos.
- Broker: canal local com ACL do usuário/admin, validação independente de identidade, versão, schema, tamanho, autorização e IDs; sem comandos genéricos. Verificar caminho e assinatura da própria instalação. Não aceitar requisição remota.

## Máquina de estados
Discovered → Planned → AwaitingConsent → Prepared → Applying → Verifying → Verified; branches Skipped, Denied, Failed, Partial, RebootPending, RollbackPending, RolledBack, Conflict, ManualRecovery. Persistir transições antes/depois. Na reinicialização, reavaliar estado real; não reaplicar cegamente. Compare-and-swap para recuperação; não sobrescrever alteração externa.

## Monitoramento
Timer adaptativo: iniciar 1 s em tela, 5–15 s em bandeja, coleta pesada sob demanda, suspender quando apropriado; valores são parâmetros iniciais e dependem de benchmark. Limitar buffers, tempo e tamanho ETW. UI usa dispatcher e cancelamento ao navegar. Métricas derivadas explicitam unidade e método. CPU por delta do tempo de processo / (tempo monotônico × processadores lógicos aplicáveis), considerar grupos e limites. Separar working set e private bytes.

## Revisão 2.0
WorkloadObserver (somente leitura, PID+start time+session, amostragem sincronizada), SessionClassifier (explicável, confidence e unknown), FrameStatistics (core puro), CaptureAdapter (PresentMon versão fixada, CSV validado), EvidenceStore (metadados, retenção) e NavigationRouter. UI não coleta ETW pesado; captura limitada e explícita. Nenhum driver adicional no release inicial. Adaptadores não suportados retornam N/D. Catálogo nunca executa payload.

**Regra prevalente 2.0:** não empacotar drivers de kernel próprios ou adicionais de monitoramento; atualização de driver de dispositivo somente pelo fluxo oficial, separado e consentido de F19. Sensor indisponível permanece N/D.

## Revisão 3.1 — IGNITE
Leia docs/21_BRAND_MIGRATION.md a 33_RELEASE_CLOSURE.md. F19/F20, core parking, debloat granular e ciclo têm gates próprios AC41–AC76; 9 áreas/20 módulos. Regras de não distribuir driver de kernel próprio/de monitoramento preservadas; atualizações oficiais de driver de dispositivo exclusivamente F19, por seleção/consentimento e homologação. Tuning ativo não faz parte do primeiro release. Não aplique nenhuma mudança a host de desenvolvimento. Estado do produto NOT_RUN; revisão independente e entrega autocontida obrigatórias.

Novos contratos: CpuTopologyProvider com grupos, CPU set ID, physical map e flags; DebloatInventoryProvider + CategoryPlan; DriverInventory/OfferMatcher (offer identity+revision/ID, source/policy/status); DriverUpdateHandler (typed WUA, candidate); TuningCapabilityProvider (read-only); OptimizationSession progress e plan hash. Não duplicar monitores ou brokers. Dados e journal com schema versionado; ver docs/22–26.

## Complemento normativo 3.1
Docs/28–33 e catalog/navigation.json prevalecem: CPU e Aplicativos próprias, mapa/controle de estacionamento apenas CPU/Estacionamento; quatro temas, drivers ausentes distintos de ofertas, checklist granular. AC01–AC76. Nenhuma alteração privilegiada no host de desenvolvimento nem PASS sem evidência.
