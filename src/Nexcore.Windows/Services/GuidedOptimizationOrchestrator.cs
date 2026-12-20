using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Nexcore.Core.Contracts;
using Nexcore.Core.Optimization;
using Nexcore.Core.Planning;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

/// <summary>
/// Auditable, cancellable IGNITE 3.1 Guided Optimization Flow (OP01-OP03, AC54-AC57, catalog/flow_contract.json).
/// - Runs off the UI thread (Task.Run) so WPF never freezes.
/// - Discovery starts read-only with indeterminate progress and zero fake ETA.
/// - Freezes SHA-256 PlanHash in OP01 and validates PlanHash + TTL (15m) + unit membership in OP02.
/// - NEVER mutates drivers, tuning/overclock, power profiles, core parking, or R2 file deletions in one-click cycle.
/// - Progress counts real work units (attempted &amp; verified separately), capped at 99% until terminal state.
/// </summary>
public sealed class GuidedOptimizationOrchestrator
{
    private readonly SystemInventoryProvider _inventory;
    private readonly HardwareMetricsProvider _hardware;
    private readonly PowerPlanService _powerPlans;
    private readonly StartupInventoryService _startup;
    private readonly StorageCleanupService _storage;
    private readonly PrivacyAndRegistryService _privacyRegistry;
    private readonly RecoveryJournalStore _journal;
    private readonly ExecutionPlanner _planner = new();

    [DllImport("dnsapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DnsFlushResolverCache();

    public GuidedOptimizationOrchestrator(
        SystemInventoryProvider inventory,
        HardwareMetricsProvider hardware,
        PowerPlanService powerPlans,
        StartupInventoryService startup,
        StorageCleanupService storage,
        PrivacyAndRegistryService privacyRegistry,
        RecoveryJournalStore journal)
    {
        _inventory = inventory;
        _hardware = hardware;
        _powerPlans = powerPlans;
        _startup = startup;
        _storage = storage;
        _privacyRegistry = privacyRegistry;
        _journal = journal;
    }

    public Task<GuidedOptimizationPlan> PreparePlanAsync(
        string scenarioGoal,
        int retentionDays,
        IReadOnlyList<string> detectedConflicts,
        IProgress<GuidedStepProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            var corrId = Guid.NewGuid();
            const string secBadge = "Somente leitura • Sem alteração automática • Proteções preservadas";

            progress?.Report(new GuidedStepProgress(
                FlowPhaseState.Discovering,
                AttemptedUnits: 0,
                VerifiedUnits: 0,
                TotalUnits: null,
                Percent: null,
                IsIndeterminate: true,
                StepTitle: "Descobrindo estado do sistema (somente leitura)",
                Subtask: $"Coletando inventário, inicialização, registro allowlisted e retenção ({scenarioGoal})...",
                ElapsedLabel: $"{sw.Elapsed.TotalSeconds:F1}s decorrido",
                SecurityStatus: secBadge,
                CanCancel: true,
                CompletedItems: []));

            await Task.Delay(120, cancellationToken).ConfigureAwait(false);

            var inv = _inventory.GetInventory();
            var cap = await _inventory.ProbeAsync("guided.optimize.now", cancellationToken).ConfigureAwait(false);
            var plans = _powerPlans.EnumeratePlans();
            var startupItems = _startup.GetStartupItems();
            var tempScan = _storage.ScanEligibleTempFiles();
            var regItems = _privacyRegistry.InspectAllowlistedKeys();

            // B03 fix: strictly safe, reversible/allowlisted R0/R1 units with real measured system effect
            // (NEVER mass process kill, RAM standby purge, Defender/security touch, drivers, overclock or R2 app uninstall!)
            var actionable = new List<GuidedPlanWorkUnit>
            {
                new("unit.snapshot.baseline", "Recuperação", "Criar snapshot pré-execução SHA-256", "Journal SQLite WAL", RiskLevel.R0, true,
                    "Registra estado anterior antes de qualquer manutenção local."),
                new("unit.dns.cache.flush", "Rede • DNS", "Limpar cache local do resolvedor DNS (DnsFlushResolverCache)", "Cache volátil do Windows", RiskLevel.R1, true,
                    "Ação nativa documentada e totalmente reversível que remove entradas DNS expiradas sem alterar servidores configurados."),
                new("unit.registry.verify", "Registro & Auditoria", $"Verificar {regItems.Count} chaves allowlisted (somente leitura)", "Registry Inspector", RiskLevel.R0, true,
                    "Confirma baseline sem escrita (política deny_write)."),
                new("unit.journal.retention", "Manutenção Local", $"Aplicar retenção do journal IGNITE ({retentionDays} dias)", "Armazenamento local IGNITE", RiskLevel.R1, true,
                    "Manutenção local restrita à retenção de registros antigos do próprio IGNITE.")
            };

            var oldEligibleTemp = tempScan.Items
                .Where(i => i.IsEligible && !i.IsReparsePoint && !i.IsInUse && (DateTimeOffset.UtcNow - i.LastWriteUtc) >= TimeSpan.FromHours(24))
                .ToList();
            var frozenTempItems = oldEligibleTemp
                .Select(i => new FrozenTempCleanupItem(i.FullPath, i.Category, i.SizeBytes, i.LastWriteUtc))
                .ToList();
            long oldEligibleTempBytes = oldEligibleTemp.Sum(i => i.SizeBytes);

            if (frozenTempItems.Count > 0)
            {
                actionable.Insert(2, new GuidedPlanWorkUnit(
                    "unit.temp.allowlisted",
                    "Armazenamento • Temporários",
                    $"Limpar até {frozenTempItems.Count} arquivo(s) temporário(s) congelado(s) ({oldEligibleTempBytes / (1024.0 * 1024.0):F2} MB)",
                    "Lista congelada em OP01 (%TEMP% >24h, sem symlinks/em uso)",
                    RiskLevel.R1,
                    true,
                    "Escopo congelado em OP01 com validação anti-TOCTOU; preserva Documentos, Downloads, saves, navegadores e arquivos em uso."));
            }

            var excluded = new List<GuidedPlanWorkUnit>
            {
                new("excl.drivers", "Drivers", "Atualização/instalação de drivers", "Central de drivers (F19)", RiskLevel.R2, false,
                    "Excluído do fluxo rápido (flow_contract.json): drivers exigem revisão individual."),
                new("excl.tuning", "CPU / Tuning", "Overclock, voltagem ou tuning de hardware", "Somente leitura (F20)", RiskLevel.R2, false,
                    "Excluído do fluxo rápido: IGNITE nunca escreve em voltagem, MSR ou firmware."),
                new("excl.power.parking", "CPU / Energia e Estacionamento", "Perfis de energia (CP02) e Core Parking (CP01)", "Módulo CPU", RiskLevel.R1, false,
                    "Excluído do fluxo rápido (AC65): ajustes de energia e parking são independentes e explícitos."),
                new("excl.apps.r2", "Debloat / Aplicativos / Temporários recentes (R2)", $"Desinstalação de apps e exclusões R2 (<24h ou fora de %TEMP%: {Math.Max(0, tempScan.EligibleCount - frozenTempItems.Count)} recente(s))", "Revisão R2 individual", RiskLevel.R2, false,
                    "Exclusões R2 (apps e arquivos fora da lista congelada %TEMP% >24h) exigem revisão explícita em Debloat, Aplicativos ou Armazenamento (F11).")
            };

            var candidateActions = new List<PlannedAction>
            {
                new(new ActionDefinition("inventory.system", "F01", RiskLevel.R0, ActionMode.ReadOnly, ["S01"], ["AC01"], RollbackKind.None, "Auditoria de plataforma", false, false, ["capability"], "provider_quality"),
                    "local_system", "Leitura inicial", "Leitura verificada", false, false, false, cap),
                new(new ActionDefinition("settings.local", "F18", RiskLevel.R1, ActionMode.Candidate, ["S12"], ["AC25"], RollbackKind.CompareAndSwap, "Manutenção local IGNITE", false, false, ["capability"], "required"),
                    "local_ignite_state", $"Retenção {retentionDays}d", $"Retenção {retentionDays}d verificada", false, true, false, cap)
            };

            var planOutcome = _planner.BuildPlan(candidateActions);
            string frozenHash = ComputePlanDigest(approvedGoal: scenarioGoal, actionable, frozenTempItems);

            string summary = $"Plano congelado ({actionable.Count} unidade(s) seguras • {excluded.Count} categoria(s) excluída(s) por política • {plans.Count} plano(s) de energia preservado(s) • Conflitos: {(detectedConflicts.Count > 0 ? string.Join(", ", detectedConflicts) : "Nenhum")}).";

            progress?.Report(new GuidedStepProgress(
                FlowPhaseState.PlanReady,
                AttemptedUnits: 0,
                VerifiedUnits: 0,
                TotalUnits: actionable.Count,
                Percent: 0,
                IsIndeterminate: false,
                StepTitle: "Prévia pronta para revisão",
                Subtask: summary,
                ElapsedLabel: $"{sw.Elapsed.TotalSeconds:F1}s decorrido",
                SecurityStatus: $"Hash congelado: {frozenHash[..12]}… • Aguardando confirmação",
                CanCancel: true,
                CompletedItems: [summary]));

            return new GuidedOptimizationPlan(
                corrId,
                scenarioGoal,
                frozenHash,
                DateTimeOffset.UtcNow,
                actionable,
                excluded,
                summary,
                frozenTempItems);
        }, cancellationToken);
    }

    public Task<GuidedOptimizationReport> ExecuteApprovedPlanAsync(
        GuidedOptimizationPlan approvedPlan,
        int retentionDays,
        IReadOnlyList<string> detectedConflicts,
        IProgress<GuidedStepProgress> progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approvedPlan);

        return Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            var corrId = approvedPlan.CorrelationId;
            var completed = new List<string>();
            var changed = new List<OptimizationReportItem>();
            var unchanged = new List<OptimizationReportItem>();
            var rebootReq = new List<OptimizationReportItem>();
            var reversible = new List<OptimizationReportItem>();

            // P1-3 & P2-2 fix: recompute canonical frozen PlanHash (including frozen temp candidates) and check TTL (15m)!
            string recomputedDigest = ComputePlanDigest(
                approvedPlan.ScenarioGoal,
                approvedPlan.ActionableUnits,
                approvedPlan.FrozenTempCandidates ?? []);
            bool hashValid = !string.IsNullOrWhiteSpace(approvedPlan.PlanHash)
                && approvedPlan.PlanHash.Length == 64
                && string.Equals(approvedPlan.PlanHash, recomputedDigest, StringComparison.OrdinalIgnoreCase);
            bool notExpired = (DateTimeOffset.UtcNow - approvedPlan.PreparedUtc) <= TimeSpan.FromMinutes(15);
            if (!hashValid || !notExpired || approvedPlan.ActionableUnits.Count == 0)
            {
                sw.Stop();
                string reason = !hashValid ? "Hash SHA-256 do plano inválido."
                    : !notExpired ? "Plano expirado (>15 min); gere uma nova prévia (OP01)."
                    : "Plano sem unidades elegíveis.";
                return new GuidedOptimizationReport(
                    corrId, approvedPlan.PlanHash, null, FlowPhaseState.Blocked, false, 0, 0,
                    DateTimeOffset.UtcNow, sw.Elapsed, changed,
                    [new("Validação de Plano", "Execução bloqueada", reason, "Bloqueado", false, false, DataOriginKind.Real)],
                    rebootReq, reversible, [], reason);
            }

            var unitIds = new HashSet<string>(approvedPlan.ActionableUnits.Select(u => u.UnitId), StringComparer.Ordinal);
            int totalUnits = approvedPlan.ActionableUnits.Count + 1; // +1 final verification unit
            int attempted = 0;
            int verified = 0;
            string securityBadge = $"Plano {approvedPlan.PlanHash[..12]}… • Zero driver de kernel";

            void EmitUnit(FlowPhaseState state, string title, string subtask, bool canCancel, bool isTerminal = false)
            {
                int boundedAttempted = Math.Min(attempted, totalUnits);
                int? pct = IgnitePolicyContracts.CalculateWorkUnitProgress(boundedAttempted, totalUnits, isTerminal);
                progress.Report(new GuidedStepProgress(
                    state,
                    attempted,
                    verified,
                    totalUnits,
                    pct,
                    IsIndeterminate: false,
                    title,
                    subtask,
                    $"{sw.Elapsed.TotalSeconds:F1}s decorrido",
                    securityBadge,
                    canCancel,
                    completed.ToArray()));
            }

            CpuMetricsSnapshot? cpuBefore = null;
            MemoryMetricsSnapshot? memBefore = null;
            GpuAdapterInfo? gpuBefore = null;
            string? snapshotId = null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                cpuBefore = _hardware.SampleCpu();
                if (!cpuBefore.UsagePercent.HasValidValue)
                {
                    await Task.Delay(120, cancellationToken).ConfigureAwait(false);
                    cpuBefore = _hardware.SampleCpu();
                }
                memBefore = _hardware.SampleMemory();
                var gpusBefore = _hardware.SampleGpus();
                gpuBefore = gpusBefore.Count > 0 ? gpusBefore[0] : null;
                var inv = _inventory.GetInventory();
                var activePlan = _powerPlans.EnumeratePlans().FirstOrDefault(p => p.IsActive);

                // Unit 1: Atomic SHA-256 Snapshot BEFORE write
                if (unitIds.Contains("unit.snapshot.baseline"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EmitUnit(FlowPhaseState.Preparing, "Preparando snapshot pré-execução", "Gravando estado inicial com SHA-256 no journal SQLite WAL...", canCancel: true);
                    await Task.Delay(120, cancellationToken).ConfigureAwait(false);

                    var snapshot = RecoverySnapshot.Create(
                        corrId,
                        "guided.optimize.now",
                        $"session:{approvedPlan.ScenarioGoal}",
                        inv.UserSid,
                        "3.1.0",
                        true,
                        "SessionBaseline",
                        $"PowerPlan={activePlan?.FriendlyName ?? "N/D"}",
                        $"Scenario={approvedPlan.ScenarioGoal};Retention={retentionDays}d;PlanHash={approvedPlan.PlanHash[..12]}",
                        RollbackKind.CompareAndSwap);

                    _journal.SaveSnapshot(snapshot);
                    snapshotId = snapshot.SnapshotId;
                    _journal.AppendJournal(corrId, "guided.optimize.now", OperationState.Prepared, snapshotId,
                        $"Snapshot criado antes da execução ({approvedPlan.ScenarioGoal}), PlanHash={approvedPlan.PlanHash[..12]}.");

                    attempted++;
                    verified++;
                    securityBadge = $"Snapshot {snapshotId} protegido por SHA-256";
                    completed.Add($"Snapshot atômico criado ({snapshotId}) no journal SQLite WAL.");
                    reversible.Add(new OptimizationReportItem(
                        "Recuperação",
                        $"Snapshot de sessão ({snapshotId})",
                        "Estado registrado com Compare-and-Swap para auditoria e restauração segura na guia Recuperação.",
                        "R0 • Compare-and-Swap",
                        true, false, DataOriginKind.Real));
                }

                // Unit 1b (B03): Real native Win32 DNS Resolver Cache Flush (documented, reversible, measurable)
                long tempBytesFreed = 0;
                int tempFilesDeleted = 0;
                int tempFilesSkipped = 0;
                bool? dnsFlushedOk = null;

                if (unitIds.Contains("unit.dns.cache.flush"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EmitUnit(FlowPhaseState.Applying, "Limpando cache DNS local", "Chamando DnsFlushResolverCache() nativo (sem alterar servidores DNS)...", canCancel: true);
                    bool flushed = false;
                    try { flushed = DnsFlushResolverCache(); } catch { flushed = false; }
                    dnsFlushedOk = flushed;
                    attempted++;
                    if (flushed)
                    {
                        verified++;
                        changed.Add(new OptimizationReportItem(
                            "Rede • DNS",
                            "Cache local do resolvedor DNS limpo",
                            "DnsFlushResolverCache() confirmado pelo Windows (servidores IPv4/IPv6 preservados intactos).",
                            "R1 • Reversível (cache reconstruído sob demanda)",
                            true, false, DataOriginKind.Real));
                        completed.Add("Cache local do resolvedor DNS limpo e confirmado.");
                    }
                    else
                    {
                        unchanged.Add(new OptimizationReportItem(
                            "Rede • DNS",
                            "Cache local do resolvedor DNS",
                            "DnsFlushResolverCache retornou falso ou serviço Dnscache indisponível neste ambiente.",
                            "R1 • Ignorado com segurança",
                            false, false, DataOriginKind.Real));
                        completed.Add("Cache DNS não limpo (serviço indisponível/sem permissão).");
                    }
                }

                // Unit 1c (B03 + P1-3 fix): Execute ONLY the frozen OP01 temp candidate list (anti-TOCTOU preserved; zero OP02 re-scan!)
                if (unitIds.Contains("unit.temp.allowlisted"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EmitUnit(FlowPhaseState.Applying, "Limpando temporários congelados (%TEMP%)", "Validando identidade anti-TOCTOU e removendo somente itens aprovados na prévia OP01...", canCancel: true);
                    string[] allowedTempRoots =
                    [
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp"),
                        Path.GetTempPath()
                    ];
                    var frozenCandidates = (approvedPlan.FrozenTempCandidates ?? [])
                        .Select(f => new TempCleanupCandidate(
                            f.FullPath, f.Category, f.SizeBytes, f.LastWriteUtc,
                            IsReparsePoint: false, IsInUse: false, IsEligible: true, "Congelado em OP01"))
                        .ToList();
                    if (frozenCandidates.Count > 0)
                    {
                        var cleanRes = _storage.DeleteConfirmedFiles(frozenCandidates, allowedTempRoots);
                        tempBytesFreed = cleanRes.ReclaimedBytes;
                        tempFilesDeleted = cleanRes.DeletedCount;
                        tempFilesSkipped = cleanRes.SkippedCount;
                        attempted++;
                        verified++;

                        if (cleanRes.DeletedCount > 0)
                        {
                            changed.Add(new OptimizationReportItem(
                                "Armazenamento • Temporários",
                                $"Limpeza segura de %TEMP% ({cleanRes.DeletedCount} arquivo(s))",
                                $"{cleanRes.ReclaimedBytes / (1024.0 * 1024.0):F2} MB liberados de fato; {tempFilesSkipped} arquivo(s) modificados/em uso preservados.",
                                "R1 • Lista OP01 verificada (anti-TOCTOU)",
                                false, false, DataOriginKind.Real));
                            completed.Add($"Temporários limpos: {cleanRes.DeletedCount} arquivo(s) ({cleanRes.ReclaimedBytes / (1024.0 * 1024.0):F2} MB liberados).");
                        }
                        else
                        {
                            unchanged.Add(new OptimizationReportItem(
                                "Armazenamento • Temporários",
                                "Nenhum temporário removível agora",
                                $"Todos os {frozenCandidates.Count} arquivo(s) da prévia estavam em uso, ausentes ou alterados (TOCTOU); preservados com segurança.",
                                "R0 • Sem ação",
                                false, false, DataOriginKind.Real));
                            completed.Add("Temporários verificados: arquivos em uso/alterados preservados.");
                        }
                    }
                    else
                    {
                        attempted++;
                        verified++;
                        unchanged.Add(new OptimizationReportItem(
                            "Armazenamento • Temporários",
                            "Nenhum temporário elegível",
                            "A lista congelada da prévia não continha temporários elegíveis (>24h).",
                            "R0 • Sem ação",
                            false, false, DataOriginKind.Real));
                        completed.Add("Temporários verificados: 0 elegíveis.");
                    }
                }

                // Unit 2: Read-only allowlisted registry verification (P2-2: classify honestly under unchanged, NOT changed!)
                if (unitIds.Contains("unit.registry.verify"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EmitUnit(FlowPhaseState.Applying, "Verificando baseline de registro", "Inspecionando chaves allowlisted sob política deny_write...", canCancel: true);
                    await Task.Delay(40, cancellationToken).ConfigureAwait(false);

                    _journal.AppendJournal(corrId, "guided.optimize.now", OperationState.Applying, snapshotId, "Executando unidades seguras do plano congelado.");
                    var regItems = _privacyRegistry.InspectAllowlistedKeys();
                    attempted++;
                    verified++;
                    unchanged.Add(new OptimizationReportItem(
                        "Registro & Auditoria",
                        "Baseline de chaves allowlisted verificado (sem escrita)",
                        $"{regItems.Count} chaves documentadas inspecionadas (política deny_write preservada).",
                        "R0 • Somente leitura",
                        true, false, DataOriginKind.Real));
                    completed.Add($"Baseline de registro auditado ({regItems.Count} chaves somente leitura).");
                }

                // Unit 3: Journal retention maintenance
                if (unitIds.Contains("unit.journal.retention"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EmitUnit(FlowPhaseState.Applying, "Manutenção do journal local IGNITE", $"Verificando retenção configurada ({retentionDays} dias)...", canCancel: false);
                    await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);

                    int pruned = _journal.PruneOlderThan(retentionDays);
                    attempted++;
                    verified++;
                    if (pruned > 0)
                    {
                        changed.Add(new OptimizationReportItem(
                            "Manutenção Local",
                            "Retenção do journal IGNITE",
                            $"{pruned} registro(s) com mais de {retentionDays} dias removidos.",
                            "R1 • Local",
                            false, false, DataOriginKind.Real));
                        completed.Add($"Retenção aplicada: {pruned} registro(s) antigo(s) removido(s).");
                    }
                    else
                    {
                        unchanged.Add(new OptimizationReportItem(
                            "Manutenção Local",
                            "Retenção do journal IGNITE",
                            $"Nenhum registro acima de {retentionDays} dias para poda.",
                            "R0 • Sem ação",
                            false, false, DataOriginKind.Real));
                        completed.Add("Retenção verificada: nenhum registro antigo pendente.");
                    }
                }

                foreach (var excl in approvedPlan.ExcludedOrBlockedUnits)
                {
                    unchanged.Add(new OptimizationReportItem(
                        excl.Category,
                        excl.Title,
                        excl.Reason,
                        $"{excl.Risk} • Fora do fluxo rápido",
                        false, false, DataOriginKind.Real));
                }

                unchanged.Add(new OptimizationReportItem(
                    "Segurança do Windows",
                    "Proteções preservadas",
                    "Defender, Firewall, UAC, Windows Update, Auditoria, WebView2, Anti-cheat e RAM Standby nunca são alterados.",
                    "Protegido (Invariante)",
                    false, false, DataOriginKind.Real));

                // Final Verification Unit
                EmitUnit(FlowPhaseState.Verifying, "Verificação final de integridade", "Validando SQLite WAL + SHA-256 e telemetria real pós-execução...", canCancel: false);
                await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);

                var integrity = _journal.CheckIntegrity();
                attempted++;
                if (integrity.IsHealthy) verified++;

                _journal.AppendJournal(corrId, "guided.optimize.now", OperationState.Verified, snapshotId,
                    $"Ciclo IGNITE 3.1 verificado ({approvedPlan.ScenarioGoal}): {verified}/{attempted} unidades verificadas, journal íntegro={integrity.IsHealthy}.");
                completed.Add($"Verificação concluída: Journal {(integrity.IsHealthy ? "íntegro (SHA-256 OK)" : "requer revisão")}.");

                var terminalState = integrity.IsHealthy && verified == attempted ? FlowPhaseState.Done : FlowPhaseState.Partial;
                EmitUnit(terminalState, terminalState == FlowPhaseState.Done ? "Concluído" : "Concluído parcialmente",
                    $"{verified} de {attempted} unidade(s) verificada(s).", canCancel: false, isTerminal: true);

                var beforeAfter = BuildHonestBeforeAfter(cpuBefore, memBefore, gpuBefore, dnsFlushedOk, tempFilesDeleted, tempBytesFreed);
                sw.Stop();

                string execSummary = $"Ciclo guiado ({approvedPlan.ScenarioGoal}) finalizado ({terminalState}) em {sw.Elapsed.TotalSeconds:F1}s • " +
                                     $"Unidades: {verified}/{attempted} verificada(s) • DNS={(dnsFlushedOk == true ? "OK" : "N/A")} • Temp={tempBytesFreed / (1024.0 * 1024.0):F2} MB ({tempFilesDeleted} arq.) • Snapshot: {snapshotId}.";

                return new GuidedOptimizationReport(
                    corrId, approvedPlan.PlanHash, snapshotId, terminalState, false, attempted, verified,
                    DateTimeOffset.UtcNow, sw.Elapsed, changed, unchanged, rebootReq, reversible, beforeAfter, execSummary);
            }
            catch (OperationCanceledException)
            {
                if (snapshotId is not null)
                {
                    _journal.AppendJournal(corrId, "guided.optimize.now", OperationState.Skipped, snapshotId, "Cancelado pelo usuário durante etapa cancelável.");
                }
                EmitUnit(FlowPhaseState.Cancelled, "Cancelado pelo usuário", "Nenhuma alteração pendente foi aplicada.", canCancel: false, isTerminal: true);
                sw.Stop();
                return new GuidedOptimizationReport(
                    corrId, approvedPlan.PlanHash, snapshotId, FlowPhaseState.Cancelled, true, attempted, verified,
                    DateTimeOffset.UtcNow, sw.Elapsed, changed, unchanged, rebootReq, reversible,
                    cpuBefore is not null && memBefore is not null ? BuildHonestBeforeAfter(cpuBefore, memBefore, gpuBefore) : [],
                    "Operação cancelada com segurança pelo usuário antes de aplicar escritas pendentes.");
            }
        }, CancellationToken.None);
    }

    public async Task<GuidedOptimizationReport> ExecuteAsync(
        string scenarioGoal,
        int retentionDays,
        IReadOnlyList<string> detectedConflicts,
        IProgress<GuidedStepProgress> progress,
        CancellationToken cancellationToken)
    {
        var plan = await PreparePlanAsync(scenarioGoal, retentionDays, detectedConflicts, progress, cancellationToken).ConfigureAwait(false);
        return await ExecuteApprovedPlanAsync(plan, retentionDays, detectedConflicts, progress, cancellationToken).ConfigureAwait(false);
    }

    private static string ComputePlanDigest(
        string approvedGoal,
        IReadOnlyList<GuidedPlanWorkUnit> units,
        IReadOnlyList<FrozenTempCleanupItem> frozenTempItems)
    {
        var sb = new StringBuilder();
        sb.Append(approvedGoal).Append('|').Append(units.Count).Append('|');
        sb.Append(string.Join(",", units.Select(a => a.UnitId)));
        sb.Append("|TEMP:");
        foreach (var f in frozenTempItems.OrderBy(x => x.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(f.FullPath).Append(':').Append(f.SizeBytes).Append(':').Append(f.LastWriteUtc.UtcTicks).Append(';');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private IReadOnlyList<BeforeAfterMetricRow> BuildHonestBeforeAfter(
        CpuMetricsSnapshot cpuBefore,
        MemoryMetricsSnapshot memBefore,
        GpuAdapterInfo? gpuBefore,
        bool? dnsFlushedOk = null,
        int tempFilesDeleted = 0,
        long tempBytesFreed = 0)
    {
        var cpuAfter = _hardware.SampleCpu();
        var memAfter = _hardware.SampleMemory();
        var gpusAfter = _hardware.SampleGpus();
        var gpuAfter = gpusAfter.Count > 0 ? gpusAfter[0] : null;

        return
        [
            new("Espaço liberado (%TEMP% elegível)",
                "0,00 MB",
                $"{tempBytesFreed / (1024.0 * 1024.0):F2} MB",
                tempFilesDeleted > 0 ? $"{tempFilesDeleted} arquivo(s) removido(s) com segurança" : "Nenhum arquivo temporário removível pendente",
                DataOriginKind.Real),

            new("Cache local do resolvedor DNS",
                "Ativo",
                dnsFlushedOk == true ? "Limpo (confirmado)" : "Não executado",
                dnsFlushedOk == true ? "DnsFlushResolverCache() retornou sucesso" : "Sem alteração",
                DataOriginKind.Real),

            new("Uso de CPU",
                cpuBefore.UsagePercent.FormatDisplay(v => $"{v:F1}%"),
                cpuAfter.UsagePercent.FormatDisplay(v => $"{v:F1}%"),
                cpuBefore.UsagePercent.HasValidValue && cpuAfter.UsagePercent.HasValidValue
                    ? $"{cpuAfter.UsagePercent.Value - cpuBefore.UsagePercent.Value:+0.0;-0.0;0.0} pp"
                    : "N/D",
                cpuAfter.UsagePercent.HasValidValue ? DataOriginKind.Real : DataOriginKind.Unmeasured),

            new("RAM Disponível",
                memBefore.AvailableGb.FormatDisplay(v => $"{v:F2} GB"),
                memAfter.AvailableGb.FormatDisplay(v => $"{v:F2} GB"),
                memBefore.AvailableGb.HasValidValue && memAfter.AvailableGb.HasValidValue
                    ? $"{memAfter.AvailableGb.Value - memBefore.AvailableGb.Value:+0.00;-0.00;0.00} GB"
                    : "N/D",
                memAfter.AvailableGb.HasValidValue ? DataOriginKind.Real : DataOriginKind.Unmeasured),

            new("GPU 3D / Temperatura oficial",
                gpuBefore?.Utilization3DPercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D",
                gpuAfter?.Utilization3DPercent.FormatDisplay(v => $"{v:F1}%") ?? "N/D",
                gpuAfter?.TemperatureCelsius.HasValidValue == true
                    ? $"Temp GPU oficial: {gpuAfter.TemperatureCelsius.Value:F1} °C"
                    : "Temp CPU/GPU: N/D (política driver-free)",
                gpuAfter?.Utilization3DPercent.HasValidValue == true ? DataOriginKind.Real : DataOriginKind.Unmeasured),

            new("Ganho de FPS em Jogos",
                "N/D",
                "N/D",
                "Requer captura comparável A/B/C/D na guia Gaming > Benchmark",
                DataOriginKind.Unmeasured)
        ];
    }
}
