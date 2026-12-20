using Nexcore.Core.Contracts;

namespace Nexcore.Recovery;

public interface IStateRollbackAdapter
{
    string ActionId { get; }
    Task<(bool Exists, string? CurrentValue)> ReadCurrentValueAsync(string scope, CancellationToken cancellationToken = default);
    Task<bool> RestorePreviousValueAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken = default);
}

/// <summary>
/// Enforces compare-and-swap recovery: never overwrites external changes and never claims rollback for irreversible R2 actions (AC03, AC14, AC18, AC34).
/// </summary>
public sealed class CompareAndSwapRollbackEngine
{
    private readonly RecoveryJournalStore _journal;
    private readonly Dictionary<string, IStateRollbackAdapter> _adapters;

    public CompareAndSwapRollbackEngine(
        RecoveryJournalStore journal,
        IEnumerable<IStateRollbackAdapter> adapters)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _adapters = (adapters ?? []).ToDictionary(a => a.ActionId, StringComparer.OrdinalIgnoreCase);
    }

    public async Task<RollbackOutcome> TryRollbackAsync(
        string snapshotId,
        CancellationToken cancellationToken = default)
    {
        var snapshot = _journal.GetSnapshotById(snapshotId);
        if (snapshot is null)
        {
            return new RollbackOutcome(snapshotId, OperationState.ManualRecovery, false, "Snapshot não encontrado no journal.");
        }

        if (!snapshot.VerifyIntegrity())
        {
            _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.ManualRecovery, snapshotId,
                "Snapshot corrompido (SHA-256 inválido); reversão automática bloqueada.");
            return new RollbackOutcome(snapshotId, OperationState.ManualRecovery, false,
                "Integridade do snapshot violada; restauração automática bloqueada.");
        }

        if (snapshot.RollbackKind != RollbackKind.CompareAndSwap)
        {
            _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.Skipped, snapshotId,
                "Operação sem reversão automática suportada (R2/irreversível).");
            return new RollbackOutcome(snapshotId, OperationState.Skipped, false,
                "Esta operação (ex.: exclusão/desinstalação) não possui reversão automática garantida.");
        }

        if (!_adapters.TryGetValue(snapshot.ActionId, out var adapter))
        {
            return new RollbackOutcome(snapshotId, OperationState.ManualRecovery, false,
                $"Adaptador de recuperação indisponível para '{snapshot.ActionId}'.");
        }

        _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.RollbackPending, snapshotId,
            "Verificando estado atual antes da reversão compare-and-swap.");

        var (exists, currentValue) = await adapter.ReadCurrentValueAsync(snapshot.Scope, cancellationToken);
        bool matchesApplied = exists && string.Equals(currentValue, snapshot.AppliedValue, StringComparison.Ordinal);

        if (!matchesApplied)
        {
            _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.Conflict, snapshotId,
                $"Alteração externa detectada (esperado='{snapshot.AppliedValue}', atual='{currentValue ?? "<AUSENTE>"}'); reversão abortada para preservar mudança externa.");
            return new RollbackOutcome(snapshotId, OperationState.Conflict, false,
                "O estado atual difere do valor aplicado pelo NEXCORE (alteração externa detectada). Reversão cancelada com segurança.");
        }

        bool restored = await adapter.RestorePreviousValueAsync(snapshot, cancellationToken);
        if (!restored)
        {
            _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.Failed, snapshotId,
                "Falha ao restaurar estado anterior via adaptador.");
            return new RollbackOutcome(snapshotId, OperationState.Failed, false,
                "Falha ao restaurar o estado anterior.");
        }

        _journal.AppendJournal(snapshot.CorrelationId, snapshot.ActionId, OperationState.RolledBack, snapshotId,
            $"Estado anterior restaurado com sucesso (valor='{snapshot.PreviousValue ?? "<AUSENTE>"}').");
        return new RollbackOutcome(snapshotId, OperationState.RolledBack, true,
            "Estado anterior restaurado e verificado via compare-and-swap.");
    }
}
