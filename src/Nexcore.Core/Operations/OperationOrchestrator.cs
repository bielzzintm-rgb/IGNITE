using System.Diagnostics;
using Nexcore.Core.Contracts;

namespace Nexcore.Core.Operations;

public sealed record OperationRunOutcome(
    string OperationId,
    string ActionId,
    OperationStage FinalStage,
    string Summary,
    int ProcessedItems,
    int VerifiedItems,
    int? TotalItems,
    TimeSpan Elapsed,
    TimeSpan InitialFeedbackLatency,
    string? TechnicalDetails = null,
    string? FailedItem = null,
    string? NextActionHint = null);

public sealed record OperationLogEntry(
    DateTimeOffset TimestampUtc,
    string OperationId,
    string ActionId,
    OperationStage Stage,
    string Message);

public sealed class OperationContext
{
    private readonly Action<OperationProgressSnapshot> _emit;
    private readonly Stopwatch _stopwatch;
    private readonly object _stateLock = new();
    private OperationProgressSnapshot _current;

    public string OperationId { get; }
    public string ActionId { get; }
    public string Title { get; }
    public CancellationToken CancellationToken { get; }

    internal OperationContext(
        string operationId,
        string actionId,
        string title,
        Stopwatch stopwatch,
        OperationProgressSnapshot initialSnapshot,
        Action<OperationProgressSnapshot> emit,
        CancellationToken cancellationToken)
    {
        OperationId = operationId;
        ActionId = actionId;
        Title = title;
        _stopwatch = stopwatch;
        _current = initialSnapshot;
        _emit = emit;
        CancellationToken = cancellationToken;
    }

    public OperationProgressSnapshot CurrentSnapshot
    {
        get { lock (_stateLock) return _current; }
    }

    public void Report(
        OperationStage stage,
        string currentActivity,
        double? percentComplete = null,
        int? processedItems = null,
        int? totalItems = null,
        int? verifiedItems = null,
        int? retryCount = null,
        bool? canCancelSafely = null,
        string? cancelDisabledReason = null,
        string? summary = null,
        string? technicalDetails = null,
        string? failedItem = null,
        string? nextActionHint = null)
    {
        double? clampedPct = null;
        if (percentComplete.HasValue && double.IsFinite(percentComplete.Value))
        {
            clampedPct = System.Math.Clamp(System.Math.Round(percentComplete.Value, 1), 0.0, 100.0);
        }

        OperationProgressSnapshot next;
        lock (_stateLock)
        {
            next = _current with
            {
                Stage = stage,
                StageLabel = FormatStageLabel(stage),
                CurrentActivity = string.IsNullOrWhiteSpace(currentActivity) ? _current.CurrentActivity : currentActivity,
                PercentComplete = clampedPct,
                ProcessedItems = processedItems ?? _current.ProcessedItems,
                TotalItems = totalItems ?? _current.TotalItems,
                VerifiedItems = verifiedItems ?? _current.VerifiedItems,
                RetryCount = retryCount ?? _current.RetryCount,
                CanCancelSafely = canCancelSafely ?? _current.CanCancelSafely,
                CancelDisabledReason = cancelDisabledReason ?? (canCancelSafely == true ? null : _current.CancelDisabledReason),
                Elapsed = _stopwatch.Elapsed,
                TimestampUtc = DateTimeOffset.UtcNow,
                Summary = summary ?? _current.Summary,
                TechnicalDetails = technicalDetails ?? _current.TechnicalDetails,
                FailedItem = failedItem ?? _current.FailedItem,
                NextActionHint = nextActionHint ?? _current.NextActionHint
            };
            _current = next;
        }
        _emit(next);
    }

    public static string FormatStageLabel(OperationStage stage) => stage switch
    {
        OperationStage.Idle => "Pronto",
        OperationStage.Analyzing => "Analisando",
        OperationStage.AwaitingConfirmation => "Aguardando confirmação",
        OperationStage.AwaitingUac => "Aguardando autorização (UAC)",
        OperationStage.Preparing => "Preparando…",
        OperationStage.Executing => "Em execução",
        OperationStage.Cancelling => "Cancelamento solicitado",
        OperationStage.Verifying => "Verificando readback",
        OperationStage.Completed => "Concluído e verificado",
        OperationStage.Partial => "Concluído parcialmente",
        OperationStage.Failed => "Falhou",
        OperationStage.Blocked => "Bloqueado",
        OperationStage.Cancelled => "Cancelado",
        OperationStage.RebootRequired => "Reinício necessário",
        _ => "Em andamento"
    };
}

/// <summary>
/// Single unified async operation orchestrator for IGNITE 5.5 (UX-PROGRESS-01..06, hardened for P1-4).
/// - Tracks active operations per OperationId so concurrent lightweight ops NEVER overwrite/break heavy-op cancellation.
/// - Serializes progress delivery to eliminate out-of-order or post-terminal UI state reverts.
/// </summary>
public sealed class OperationOrchestrator
{
    private sealed class ActiveOperationState
    {
        public required string OperationId { get; init; }
        public required bool IsHeavy { get; init; }
        public required CancellationTokenSource Cts { get; init; }
        public required OperationProgressSnapshot Latest { get; set; }
        public bool IsTerminal { get; set; }
    }

    private readonly object _gate = new();
    private readonly object _emitSerialLock = new();
    private readonly HashSet<string> _activeScopes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ActiveOperationState> _activeOps = new(StringComparer.Ordinal);
    private readonly List<OperationLogEntry> _logs = [];
    private string? _primaryDisplayOpId;
    private OperationProgressSnapshot? _latestSnapshot;
    private long _lastCoalescedTicks;
    private bool _hasActiveHeavyOperation;

    public event Action<OperationProgressSnapshot>? ProgressChanged;

    public bool IsHeavyOperationRunning
    {
        get { lock (_gate) return _hasActiveHeavyOperation; }
    }

    public OperationProgressSnapshot? LatestSnapshot
    {
        get { lock (_gate) return _latestSnapshot; }
    }

    public IReadOnlyList<OperationLogEntry> GetRecentLogs(int max = 100)
    {
        lock (_gate)
        {
            int take = System.Math.Clamp(max, 1, 500);
            return _logs.Count <= take ? _logs.ToArray() : _logs.Skip(_logs.Count - take).ToArray();
        }
    }

    public bool RequestCancel()
    {
        CancellationTokenSource? cts;
        OperationProgressSnapshot? cancellingSnap;
        lock (_gate)
        {
            // Prefer active heavy operation, otherwise primary active non-terminal operation (P1-4)
            ActiveOperationState? target = _activeOps.Values.FirstOrDefault(o => o.IsHeavy && !o.IsTerminal)
                ?? (_primaryDisplayOpId is not null && _activeOps.TryGetValue(_primaryDisplayOpId, out var p) && !p.IsTerminal ? p : null)
                ?? _activeOps.Values.FirstOrDefault(o => !o.IsTerminal);

            if (target is null || !target.Latest.CanCancelSafely)
                return false;

            cts = target.Cts;
            cancellingSnap = target.Latest with
            {
                Stage = OperationStage.Cancelling,
                StageLabel = OperationContext.FormatStageLabel(OperationStage.Cancelling),
                CurrentActivity = "Cancelamento cooperativo solicitado — encerrando em ponto seguro…",
                TimestampUtc = DateTimeOffset.UtcNow
            };
            target.Latest = cancellingSnap;
            _latestSnapshot = cancellingSnap;
        }

        try { cts.Cancel(); } catch (ObjectDisposedException) { return false; }

        DispatchSerialized(cancellingSnap);
        return true;
    }

    public async Task<OperationRunOutcome> RunAsync(
        string actionId,
        string title,
        string conflictScope,
        bool isHeavyOperation,
        bool canCancelSafely,
        Func<OperationContext, Task<OperationRunOutcome>> work,
        string? cancelDisabledReason = null,
        CancellationToken externalCancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(work);

        var sw = Stopwatch.StartNew();
        string opId = $"OP-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";

        CancellationTokenSource linkedCts;
        OperationProgressSnapshot initial;
        lock (_gate)
        {
            if (_activeScopes.Contains(conflictScope) || (isHeavyOperation && _hasActiveHeavyOperation))
            {
                string blockedSummary = isHeavyOperation && _hasActiveHeavyOperation
                    ? "Outra operação pesada já está em andamento. Aguarde a conclusão antes de iniciar nova tarefa."
                    : $"A operação '{title}' já está em andamento (reentrância bloqueada).";

                AppendLog(opId, actionId, OperationStage.Blocked, blockedSummary);
                return new OperationRunOutcome(opId, actionId, OperationStage.Blocked, blockedSummary, 0, 0, null, sw.Elapsed, sw.Elapsed, $"ConflictScope={conflictScope}", null, "Aguarde a operação ativa terminar.");
            }

            _activeScopes.Add(conflictScope);
            if (isHeavyOperation)
                _hasActiveHeavyOperation = true;

            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellation);
            initial = new OperationProgressSnapshot(
                opId,
                actionId,
                title,
                OperationStage.Preparing,
                OperationContext.FormatStageLabel(OperationStage.Preparing),
                "Preparando ambiente e validando pré-requisitos…",
                PercentComplete: null,
                ProcessedItems: 0,
                TotalItems: null,
                VerifiedItems: 0,
                RetryCount: 0,
                CanCancelSafely: canCancelSafely,
                CancelDisabledReason: canCancelSafely ? null : (cancelDisabledReason ?? "Esta operação não pode ser interrompida com segurança após iniciada."),
                Elapsed: sw.Elapsed,
                TimestampUtc: DateTimeOffset.UtcNow,
                Summary: null,
                TechnicalDetails: $"OperationId={opId} | Scope={conflictScope}");

            _activeOps[opId] = new ActiveOperationState
            {
                OperationId = opId,
                IsHeavy = isHeavyOperation,
                Cts = linkedCts,
                Latest = initial,
                IsTerminal = false
            };
            if (isHeavyOperation || !_hasActiveHeavyOperation)
                _primaryDisplayOpId = opId;
        }

        EmitForOperation(opId, initial, forceImmediate: true, isTerminal: false);
        var feedbackLatency = sw.Elapsed;
        lock (_gate)
            AppendLog(opId, actionId, OperationStage.Preparing, $"Iniciada ({title}) • feedback inicial em {feedbackLatency.TotalMilliseconds:F1} ms");

        var ctx = new OperationContext(opId, actionId, title, sw, initial, snap => EmitForOperation(opId, snap, forceImmediate: false, isTerminal: false), linkedCts.Token);

        try
        {
            await Task.Yield();
            var outcome = await Task.Run(() => work(ctx), CancellationToken.None).ConfigureAwait(false);

            var finalStage = outcome.FinalStage;
            double? finalPct = finalStage == OperationStage.Completed && outcome.TotalItems is > 0
                ? 100.0
                : ctx.CurrentSnapshot.PercentComplete;

            var finalSnap = ctx.CurrentSnapshot with
            {
                Stage = finalStage,
                StageLabel = OperationContext.FormatStageLabel(finalStage),
                CurrentActivity = outcome.Summary,
                PercentComplete = finalPct,
                ProcessedItems = outcome.ProcessedItems,
                TotalItems = outcome.TotalItems ?? ctx.CurrentSnapshot.TotalItems,
                VerifiedItems = outcome.VerifiedItems,
                CanCancelSafely = false,
                Elapsed = sw.Elapsed,
                TimestampUtc = DateTimeOffset.UtcNow,
                Summary = outcome.Summary,
                TechnicalDetails = outcome.TechnicalDetails ?? ctx.CurrentSnapshot.TechnicalDetails,
                FailedItem = outcome.FailedItem,
                NextActionHint = outcome.NextActionHint
            };

            EmitForOperation(opId, finalSnap, forceImmediate: true, isTerminal: true);
            lock (_gate)
                AppendLog(opId, actionId, finalStage, $"{outcome.Summary} ({sw.Elapsed.TotalMilliseconds:F0} ms)");

            return outcome with { Elapsed = sw.Elapsed, InitialFeedbackLatency = feedbackLatency };
        }
        catch (OperationCanceledException)
        {
            string cancelMsg = "Operação cancelada pelo usuário em ponto seguro; nenhuma mutação parcial foi confirmada como sucesso.";
            var cancelSnap = ctx.CurrentSnapshot with
            {
                Stage = OperationStage.Cancelled,
                StageLabel = OperationContext.FormatStageLabel(OperationStage.Cancelled),
                CurrentActivity = cancelMsg,
                CanCancelSafely = false,
                Elapsed = sw.Elapsed,
                TimestampUtc = DateTimeOffset.UtcNow,
                Summary = cancelMsg
            };
            EmitForOperation(opId, cancelSnap, forceImmediate: true, isTerminal: true);
            lock (_gate)
                AppendLog(opId, actionId, OperationStage.Cancelled, cancelMsg);
            return new OperationRunOutcome(opId, actionId, OperationStage.Cancelled, cancelMsg, ctx.CurrentSnapshot.ProcessedItems, ctx.CurrentSnapshot.VerifiedItems, ctx.CurrentSnapshot.TotalItems, sw.Elapsed, feedbackLatency);
        }
        catch (Exception ex)
        {
            string failMsg = $"Falha operacional em '{title}': {ex.Message}";
            var failSnap = ctx.CurrentSnapshot with
            {
                Stage = OperationStage.Failed,
                StageLabel = OperationContext.FormatStageLabel(OperationStage.Failed),
                CurrentActivity = failMsg,
                CanCancelSafely = false,
                Elapsed = sw.Elapsed,
                TimestampUtc = DateTimeOffset.UtcNow,
                Summary = failMsg,
                TechnicalDetails = $"{ex.GetType().Name}: {ex.Message}",
                NextActionHint = "Verifique os detalhes técnicos e o histórico de recuperação antes de tentar novamente."
            };
            EmitForOperation(opId, failSnap, forceImmediate: true, isTerminal: true);
            lock (_gate)
                AppendLog(opId, actionId, OperationStage.Failed, failMsg);
            return new OperationRunOutcome(opId, actionId, OperationStage.Failed, failMsg, ctx.CurrentSnapshot.ProcessedItems, ctx.CurrentSnapshot.VerifiedItems, ctx.CurrentSnapshot.TotalItems, sw.Elapsed, feedbackLatency, failSnap.TechnicalDetails, title, failSnap.NextActionHint);
        }
        finally
        {
            OperationProgressSnapshot? restoreHeavySnap = null;
            lock (_gate)
            {
                _activeScopes.Remove(conflictScope);
                if (isHeavyOperation)
                    _hasActiveHeavyOperation = false;
                _activeOps.Remove(opId);

                if (_primaryDisplayOpId == opId)
                {
                    var remainingHeavy = _activeOps.Values.FirstOrDefault(o => o.IsHeavy && !o.IsTerminal)
                        ?? _activeOps.Values.FirstOrDefault(o => !o.IsTerminal);
                    _primaryDisplayOpId = remainingHeavy?.OperationId;
                    if (remainingHeavy is not null)
                    {
                        _latestSnapshot = remainingHeavy.Latest;
                        restoreHeavySnap = remainingHeavy.Latest;
                    }
                }
            }
            if (restoreHeavySnap is not null)
                DispatchSerialized(restoreHeavySnap);

            linkedCts.Dispose();
        }
    }

    private void EmitForOperation(string opId, OperationProgressSnapshot snapshot, bool forceImmediate, bool isTerminal)
    {
        bool shouldDispatch = false;
        lock (_gate)
        {
            if (!_activeOps.TryGetValue(opId, out var opState) || opState.IsTerminal)
                return; // Reject late post-terminal callbacks (P1-4/P1-6)

            bool stageChanged = opState.Latest.Stage != snapshot.Stage;
            opState.Latest = snapshot;
            if (isTerminal)
                opState.IsTerminal = true;

            // Do not let a lightweight op hijack the UI progress bar while a heavy op owns display
            if (!opState.IsHeavy && _hasActiveHeavyOperation && _primaryDisplayOpId != opId)
                return;

            long nowTicks = Stopwatch.GetTimestamp();
            double elapsedMs = (nowTicks - _lastCoalescedTicks) * 1000.0 / Stopwatch.Frequency;
            if (forceImmediate || stageChanged || isTerminal || elapsedMs >= 60.0)
            {
                _lastCoalescedTicks = nowTicks;
                shouldDispatch = true;
            }
            _latestSnapshot = snapshot;
        }

        if (shouldDispatch)
            DispatchSerialized(snapshot);
    }

    private void DispatchSerialized(OperationProgressSnapshot snapshot)
    {
        lock (_emitSerialLock)
        {
            ProgressChanged?.Invoke(snapshot);
        }
    }

    private void AppendLog(string opId, string actionId, OperationStage stage, string message)
    {
        _logs.Add(new OperationLogEntry(DateTimeOffset.UtcNow, opId, actionId, stage, message));
        if (_logs.Count > 500)
            _logs.RemoveRange(0, _logs.Count - 500);
    }
}
