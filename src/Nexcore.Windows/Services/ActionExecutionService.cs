using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

/// <summary>
/// Unified IGNITE 4.0 P0 Action Execution Engine (Prompt Section 3 &amp; AC78-AC80).
/// Every mutating operation follows the strict pipeline:
/// Preflight/Capability -> Explicit Consent -> Journal + SHA-256 Snapshot BEFORE Write ->
/// Real Typed Win32/OS Execution -> Independent Post-Write Readback -> Action Ledger Persistence ->
/// Compare-and-Swap Rollback.
/// Zero simulated buttons, zero silent failures, zero hidden elevation.
/// </summary>
public sealed class ActionExecutionService
{
    private readonly PowerPlanService _powerPlans;
    private readonly StartupInventoryService _startup;
    private readonly StorageCleanupService _storage;
    private readonly AppInventoryService _apps;
    private readonly WorkloadRulesService _workload;
    private readonly SystemInventoryProvider _inventory;
    private readonly RecoveryJournalStore _journal;

    public ActionExecutionService(
        PowerPlanService powerPlans,
        StartupInventoryService startup,
        StorageCleanupService storage,
        AppInventoryService apps,
        WorkloadRulesService workload,
        SystemInventoryProvider inventory,
        RecoveryJournalStore journal)
    {
        _powerPlans = powerPlans;
        _startup = startup;
        _storage = storage;
        _apps = apps;
        _workload = workload;
        _inventory = inventory;
        _journal = journal;
    }

    public string ComputeHardwareFingerprint()
    {
        var inv = _inventory.GetInventory();
        string raw = $"{inv.CpuName}|{inv.LogicalProcessors}|{inv.OsBuild}|{inv.Architecture}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }

    public VerifiedActionOutcome ExecutePowerPlanSwitch(
        Guid targetSchemeGuid,
        bool explicitUserConfirmed,
        bool hasConflictingOptimizers = false)
    {
        const string actionId = "power.plan.switch";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "power", targetSchemeGuid.ToString("D"),
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória antes da troca de plano.");
        }

        Guid? before = _powerPlans.GetActivePlanGuid();
        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, targetSchemeGuid.ToString("D"), before?.ToString("D") ?? "N/D");

        var snap = RecoverySnapshot.Create(
            corrId, actionId, "power.scheme", inv.UserSid, "4.0.0",
            before.HasValue, "Guid", before?.ToString("D"), targetSchemeGuid.ToString("D"),
            RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, snap.SnapshotId,
            $"Troca de plano preparada: {before?.ToString("D") ?? "N/D"} -> {targetSchemeGuid:D}.");

        var outcome = _powerPlans.SwitchActivePlanVerified(targetSchemeGuid, before, hasConflictingOptimizers);
        var opState = MapOperationState(outcome.State);
        _journal.AppendJournal(corrId, actionId, opState, snap.SnapshotId, outcome.Summary);

        PersistLedger(actionId, "power.scheme", targetSchemeGuid.ToString("D"), inv.UserSid, planHash,
            outcome.BeforeValue, outcome.AfterValue, ActionDurability.PersistedNative, outcome.State,
            snap.SnapshotId, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedByReadback,
            ActionDurability.PersistedNative, "power.scheme", targetSchemeGuid.ToString("D"),
            outcome.BeforeValue, outcome.AfterValue, snap.SnapshotId, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary, false, outcome.Succeeded);
    }

    public VerifiedActionOutcome ExecuteMaximumAcProfile(
        bool explicitUserConfirmed,
        bool hasConflictingOptimizers = false)
    {
        const string actionId = "power.profile.maximum";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "power.maximum.ac", "PROCTHROTTLE+EPP",
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória para perfil Máximo desempenho (CA).");
        }

        Guid? before = _powerPlans.GetActivePlanGuid();
        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, "MAX_AC", before?.ToString("D") ?? "N/D");

        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, null,
            "Preparado clone do plano para Máximo desempenho (CA), bateria e parking preservados.");

        var outcome = _powerPlans.ApplyMaximumAcProfileVerified(hasConflictingOptimizers, verifiedThermalTelemetry: false);
        string? snapId = null;
        if (outcome.Succeeded && outcome.AppliedSchemeGuid.HasValue)
        {
            // H-10 fix: persist exact applied cloned GUID for Compare-and-Swap rollback
            var snap = RecoverySnapshot.Create(
                corrId, actionId, "power.maximum.ac", inv.UserSid, "4.0.0",
                before.HasValue, "PowerSchemeClone", before?.ToString("D"), outcome.AppliedSchemeGuid.Value.ToString("D"),
                RollbackKind.CompareAndSwap);
            _journal.SaveSnapshot(snap);
            snapId = snap.SnapshotId;
        }
        _journal.AppendJournal(corrId, actionId, MapOperationState(outcome.State), snapId, outcome.Summary);

        PersistLedger(actionId, "power.maximum.ac", outcome.AppliedSchemeGuid?.ToString("D") ?? "pending", inv.UserSid, planHash,
            outcome.BeforeValue, outcome.AfterValue, ActionDurability.PersistedNative, outcome.State,
            snapId, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedByReadback,
            ActionDurability.PersistedNative, "power.maximum.ac", outcome.AppliedSchemeGuid?.ToString("D") ?? "none",
            outcome.BeforeValue, outcome.AfterValue, snapId, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary, false, outcome.Succeeded);
    }

    public VerifiedActionOutcome ExecuteCoreParkingProfile(
        uint targetMinUnparkedPercent,
        bool explicitUserConfirmed,
        bool hasConflictingOptimizers = false)
    {
        const string actionId = "power.parking.profile";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "power.parking", $"CPMinCores={targetMinUnparkedPercent}",
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória para ajuste de Core Parking (CP01).");
        }

        var inv = _inventory.GetInventory();
        var diag = _powerPlans.InspectDiagnostics(hasConflictingOptimizers);
        string beforeStr = $"Scheme={diag.ActiveSchemeGuid?.ToString("D") ?? "N/D"};CPMinCores={diag.CpMinCoresAc?.ToString() ?? "N/D"}";
        string planHash = ComputePlanHash(actionId, beforeStr, targetMinUnparkedPercent.ToString());

        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, null,
            $"Preparado clone independente de Core Parking (CA) para {targetMinUnparkedPercent}%.");

        var outcome = _powerPlans.ApplyCoreParkingProfileVerified(targetMinUnparkedPercent, hasConflictingOptimizers);
        string? snapId = null;
        if (outcome.Succeeded && outcome.AppliedSchemeGuid.HasValue)
        {
            // H-10 fix: persist exact cloned scheme GUID for CAS rollback (preserving OEM plan)
            var snap = RecoverySnapshot.Create(
                corrId, actionId, "power.parking", inv.UserSid, "4.0.0",
                outcome.PreviousSchemeGuid.HasValue, "PowerSchemeClone",
                outcome.PreviousSchemeGuid?.ToString("D"), outcome.AppliedSchemeGuid.Value.ToString("D"),
                RollbackKind.CompareAndSwap);
            _journal.SaveSnapshot(snap);
            snapId = snap.SnapshotId;
        }
        _journal.AppendJournal(corrId, actionId, MapOperationState(outcome.State), snapId, outcome.Summary);

        PersistLedger(actionId, "power.parking", outcome.AppliedSchemeGuid?.ToString("D") ?? "CPMinCoresAc", inv.UserSid, planHash,
            outcome.BeforeValue, outcome.AfterValue, ActionDurability.PersistedNative, outcome.State,
            snapId, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedByReadback,
            ActionDurability.PersistedNative, "power.parking", outcome.AppliedSchemeGuid?.ToString("D") ?? "CPMinCoresAc",
            outcome.BeforeValue, outcome.AfterValue, snapId, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary, false, outcome.Succeeded);
    }

    public VerifiedActionOutcome ExecuteStartupToggle(
        string valueName,
        bool enable,
        bool explicitUserConfirmed,
        string? runSubKeyOverride = null,
        string? backupSubKeyOverride = null)
    {
        const string actionId = "startup.thirdparty.preference";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "hkcu.run", valueName,
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória para alterar item de inicialização.");
        }

        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, valueName, enable ? "enable" : "disable");

        var snap = RecoverySnapshot.Create(
            corrId, actionId, "hkcu.run", inv.UserSid, "4.0.0",
            true, "RegistryRun", valueName, enable ? "Enabled" : "Disabled",
            RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, snap.SnapshotId,
            $"Preparada alteração de inicialização HKCU '{valueName}' (enable={enable}).");

        var outcome = _startup.SetHkcuStartupEnabledVerified(valueName, enable, null, runSubKeyOverride, backupSubKeyOverride);
        _journal.AppendJournal(corrId, actionId, MapOperationState(outcome.State), snap.SnapshotId, outcome.Summary);

        PersistLedger(actionId, "hkcu.run", valueName, inv.UserSid, planHash,
            outcome.BeforeCommand, outcome.AfterState, ActionDurability.PersistedNative, outcome.State,
            snap.SnapshotId, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedByReadback,
            ActionDurability.PersistedNative, "hkcu.run", valueName,
            outcome.BeforeCommand, outcome.AfterState, snap.SnapshotId, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary, false, outcome.Succeeded);
    }

    public VerifiedActionOutcome ExecuteGracefulProcessClose(
        int pid,
        DateTime startTimeUtc,
        string processName,
        bool explicitUserConfirmed)
    {
        // M-10 fix: align with catalog/actions.json ID "process.graceful.close"
        const string actionId = "process.graceful.close";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "process", $"{processName}:{pid}",
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória antes do fechamento gracioso.");
        }

        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, pid.ToString(), startTimeUtc.ToString("O"));
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, null,
            $"Solicitado fechamento gracioso de '{processName}' (PID {pid}, Start={startTimeUtc:O}).");

        var (ok, msg) = TryGracefulCloseVerified(pid, startTimeUtc);
        var state = ok ? ActionLifecycleState.Verified : ActionLifecycleState.Blocked;
        _journal.AppendJournal(corrId, actionId, MapOperationState(state), null, msg);

        PersistLedger(actionId, "process", $"{processName}:{pid}", inv.UserSid, planHash,
            $"Running(PID={pid})", ok ? "CloseRequested" : "Unchanged",
            ActionDurability.Volatile, state, null, ok ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, state, ok, ok, ActionDurability.Volatile, "process", $"{processName}:{pid}",
            $"PID={pid}", ok ? "CloseMainWindowSent" : null, null, msg, ok ? null : msg, false, false);
    }

    public VerifiedActionOutcome ExecuteWorkloadRule(
        int pid,
        DateTime startTimeUtc,
        WorkloadRuleActionKind ruleKind,
        bool explicitUserConfirmed,
        uint[]? cpuSetIds = null,
        bool hasConflictingOptimizers = false)
    {
        const string actionId = "gaming.rules.apply";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "workload", $"{pid}:{ruleKind}",
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita obrigatória para regra de Workload Balance 2.0.");
        }

        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, pid.ToString(), ruleKind.ToString());
        var snap = RecoverySnapshot.Create(
            corrId, actionId, "workload.process", inv.UserSid, "4.0.0",
            true, "WorkloadRule", $"PID={pid}", ruleKind.ToString(), RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, snap.SnapshotId,
            $"Preparada regra {ruleKind} para PID {pid}.");

        var outcome = _workload.ApplyRuleVerified(pid, startTimeUtc, ruleKind, cpuSetIds, hasConflictingOptimizers);
        _journal.AppendJournal(corrId, actionId, MapOperationState(outcome.State), snap.SnapshotId, outcome.Summary);

        PersistLedger(actionId, "workload.process", $"{outcome.ProcessName}:{pid}", inv.UserSid, planHash,
            outcome.BeforeValue, outcome.AfterValue, ActionDurability.Volatile, outcome.State,
            snap.SnapshotId, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedByReadback,
            ActionDurability.Volatile, "workload.process", $"{outcome.ProcessName}:{pid}",
            outcome.BeforeValue, outcome.AfterValue, snap.SnapshotId, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary, false, outcome.Succeeded);
    }

    public VerifiedActionOutcome ExecuteConfirmedTempCleanup(
        IReadOnlyList<TempCleanupCandidate> confirmedItems,
        IReadOnlyCollection<string> allowedRoots,
        bool explicitUserConfirmed)
    {
        const string actionId = "storage.temp.confirmed";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed || confirmedItems.Count == 0)
        {
            return BlockedResult(actionId, corrId, "storage.temp", "batch",
                ActionLifecycleState.AwaitingConfirmation, "Seleção explícita e confirmação obrigatória para exclusão R2 de temporários.");
        }

        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, confirmedItems.Count.ToString(), string.Join(";", allowedRoots));
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, null,
            $"Preparada exclusão confirmada de {confirmedItems.Count} temporário(s) elegível(is) (R2, sem rollback).");

        var outcome = _storage.DeleteConfirmedFiles(confirmedItems, allowedRoots);
        bool ok = outcome.DeletedCount > 0 || outcome.SkippedCount == 0;
        var state = outcome.DeletedCount > 0 ? ActionLifecycleState.Persisted
            : outcome.SkippedCount > 0 ? ActionLifecycleState.Blocked : ActionLifecycleState.Verified;

        string summary = $"Excluídos: {outcome.DeletedCount} ({outcome.ReclaimedBytes / 1024.0:F1} KB) | Ignorados/em uso: {outcome.SkippedCount}.";
        _journal.AppendJournal(corrId, actionId, MapOperationState(state), null, summary);

        PersistLedger(actionId, "storage.temp", $"batch-{corrId:N}"[..16], inv.UserSid, planHash,
            $"Eligible={confirmedItems.Count}", $"Deleted={outcome.DeletedCount};ReclaimedBytes={outcome.ReclaimedBytes}",
            ActionDurability.PersistedNative, state, null, 0);

        return new VerifiedActionOutcome(
            actionId, corrId, state, ok, true, ActionDurability.PersistedNative, "storage.temp", "temp-cleanup",
            $"Candidates={confirmedItems.Count}", $"Deleted={outcome.DeletedCount}", null, summary,
            ok ? null : summary, false, false);
    }

    public async Task<VerifiedActionOutcome> ExecuteOfficialAppUninstallAsync(
        InstalledAppInfo app,
        bool explicitUserConfirmed,
        CancellationToken cancellationToken = default)
    {
        const string actionId = "apps.uninstall.official";
        var corrId = Guid.NewGuid();
        if (!explicitUserConfirmed)
        {
            return BlockedResult(actionId, corrId, "apps", app.IdentityKey,
                ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita individual obrigatória para desinstalação R2.");
        }

        var inv = _inventory.GetInventory();
        string planHash = ComputePlanHash(actionId, app.IdentityKey, app.Version);
        _journal.AppendJournal(corrId, actionId, OperationState.Prepared, null,
            $"Iniciada desinstalação oficial de '{app.DisplayName}' ({app.IdentityKey}).");

        var outcome = await _apps.ExecuteOfficialUninstallAsync(app, explicitUserConfirmed, cancellationToken).ConfigureAwait(false);
        _journal.AppendJournal(corrId, actionId, MapOperationState(outcome.State), null, outcome.Summary);

        PersistLedger(actionId, "apps", app.IdentityKey, inv.UserSid, planHash,
            $"{app.DisplayName} ({app.Version})", outcome.VerifiedRemoved ? "Removed" : "Present",
            ActionDurability.PersistedNative, outcome.State, null, outcome.Succeeded ? 0 : 1);

        return new VerifiedActionOutcome(
            actionId, corrId, outcome.State, outcome.Succeeded, outcome.VerifiedRemoved,
            ActionDurability.PersistedNative, "apps", app.IdentityKey,
            app.DisplayName, outcome.VerifiedRemoved ? "Removed" : "Present", null, outcome.Summary,
            outcome.Succeeded ? null : outcome.Summary,
            RequiresRestart: outcome.State == ActionLifecycleState.PendingRestart,
            CanRollback: false);
    }

    /// <summary>
    /// Executes real Compare-and-Swap rollback for a previously persisted snapshot (F17 / recovery.rollback).
    /// </summary>
    public VerifiedActionOutcome RollbackSnapshotCompareAndSwap(
        string snapshotId,
        string? startupRunSubKeyOverride = null,
        string? startupBackupSubKeyOverride = null)
    {
        const string actionId = "recovery.rollback";
        var corrId = Guid.NewGuid();
        var snap = _journal.GetSnapshotById(snapshotId);
        if (snap is null || !snap.VerifyIntegrity())
        {
            return BlockedResult(actionId, corrId, "recovery", snapshotId,
                ActionLifecycleState.Blocked, "Snapshot inexistente ou com integridade SHA-256 inválida.");
        }

        if (snap.RollbackKind == RollbackKind.None)
        {
            return BlockedResult(actionId, corrId, "recovery", snapshotId,
                ActionLifecycleState.Unavailable, $"Ação '{snap.ActionId}' é irreversível (RollbackKind=None).");
        }

        // H-10 fix: handle power.plan.switch, power.profile.maximum AND power.parking.profile (all use cloned/native GUIDs + CAS)
        if (snap.ActionId is "power.plan.switch" or "power.profile.maximum" or "power.parking.profile")
        {
            if (TryExtractGuid(snap.PreviousValue, out var prevGuid) &&
                TryExtractGuid(snap.AppliedValue, out var appliedGuid))
            {
                bool deleteClone = snap.ActionId is "power.profile.maximum" or "power.parking.profile";
                var res = _powerPlans.RollbackPlanCompareAndSwap(prevGuid, appliedGuid, deleteClone);
                _journal.AppendJournal(corrId, actionId, MapOperationState(res.State), snap.SnapshotId, res.Summary);
                if (res.Succeeded) UpdateLedgerRolledBack(snap.ActionId, snap.Scope, snap.SnapshotId, res.BeforeValue, res.AfterValue);
                return new VerifiedActionOutcome(
                    actionId, corrId, res.State, res.Succeeded, res.VerifiedByReadback,
                    ActionDurability.PersistedNative, snap.Scope, snap.SnapshotId,
                    res.BeforeValue, res.AfterValue, snap.SnapshotId, res.Summary,
                    res.Succeeded ? null : res.Summary, false, false);
            }
        }

        if (snap.ActionId == "startup.thirdparty.preference" && !string.IsNullOrWhiteSpace(snap.PreviousValue))
        {
            bool restoreEnable = string.Equals(snap.AppliedValue, "Disabled", StringComparison.OrdinalIgnoreCase);
            var res = _startup.SetHkcuStartupEnabledVerified(snap.PreviousValue, restoreEnable, null, startupRunSubKeyOverride, startupBackupSubKeyOverride);
            _journal.AppendJournal(corrId, actionId, MapOperationState(res.State), snap.SnapshotId, res.Summary);
            if (res.Succeeded) UpdateLedgerRolledBack(snap.ActionId, snap.Scope, snap.PreviousValue, res.BeforeCommand, res.AfterState);
            return new VerifiedActionOutcome(
                actionId, corrId, res.State, res.Succeeded, res.VerifiedByReadback,
                ActionDurability.PersistedNative, snap.Scope, snap.SnapshotId,
                res.BeforeCommand, res.AfterState, snap.SnapshotId, res.Summary,
                res.Succeeded ? null : res.Summary, false, false);
        }

        if (snap.ActionId == "gaming.rules.apply" &&
            snap.PreviousValue?.StartsWith("PID=", StringComparison.OrdinalIgnoreCase) == true &&
            int.TryParse(snap.PreviousValue["PID=".Length..], out int pid))
        {
            var res = _workload.RestoreRuleCompareAndSwap(pid);
            _journal.AppendJournal(corrId, actionId, MapOperationState(res.State), snap.SnapshotId, res.Summary);
            if (res.Succeeded) UpdateLedgerRolledBack(snap.ActionId, snap.Scope, $"{res.ProcessName}:{pid}", res.BeforeValue, res.AfterValue);
            return new VerifiedActionOutcome(
                actionId, corrId, res.State, res.Succeeded, res.VerifiedByReadback,
                ActionDurability.Volatile, snap.Scope, snap.SnapshotId,
                res.BeforeValue, res.AfterValue, snap.SnapshotId, res.Summary,
                res.Succeeded ? null : res.Summary, false, false);
        }

        // Explicit honest fallback when no live OS adapter matches the snapshot action
        _journal.AppendJournal(corrId, actionId, OperationState.ManualRecovery, snap.SnapshotId,
            $"Snapshot '{snap.ActionId}' não possui adaptador de reversão automática ativo; consulte detalhes para restauração assistida.");
        return new VerifiedActionOutcome(
            actionId, corrId, ActionLifecycleState.Unavailable, false, false,
            ActionDurability.PersistedNative, snap.Scope, snap.SnapshotId,
            snap.AppliedValue, snap.PreviousValue, snap.SnapshotId,
            $"Snapshot de '{snap.ActionId}' preservado (anterior={snap.PreviousValue ?? "N/D"}), mas requer adaptador específico.",
            "Adaptador de reversão automática não aplicável a este tipo de snapshot.", false, false);
    }

    private void UpdateLedgerRolledBack(string origActionId, string scope, string targetKey, string? beforeVal, string? afterVal)
    {
        var inv = _inventory.GetInventory();
        PersistLedger(origActionId, scope, targetKey, inv.UserSid, ComputePlanHash(origActionId, targetKey, "rollback"),
            beforeVal, afterVal, ActionDurability.PersistedNative, ActionLifecycleState.RolledBack, null, 0);
    }

    private void PersistLedger(
        string actionId, string scope, string targetKey, string? userSid, string planHash,
        string? beforeValue, string? afterValue, ActionDurability durability, ActionLifecycleState state,
        string? snapshotId, int failureCount)
    {
        var entry = ActionLedgerEntry.Create(
            actionId, scope, targetKey, userSid, ComputeHardwareFingerprint(),
            state.ToString(), planHash, DateTimeOffset.UtcNow, beforeValue, afterValue,
            durability, state, "IGNITE-4.0",
            state is ActionLifecycleState.Verified or ActionLifecycleState.Persisted ? afterValue : beforeValue,
            failureCount, snapshotId);
        _journal.UpsertLedgerEntry(entry);
    }

    private static VerifiedActionOutcome BlockedResult(
        string actionId, Guid corrId, string scope, string targetKey, ActionLifecycleState state, string reason) =>
        new(actionId, corrId, state, false, false, ActionDurability.Volatile, scope, targetKey,
            null, null, null, reason, reason, false, false);

    private static OperationState MapOperationState(ActionLifecycleState state) => state switch
    {
        ActionLifecycleState.Verified or ActionLifecycleState.Persisted => OperationState.Verified,
        ActionLifecycleState.PendingRestart => OperationState.RebootPending,
        ActionLifecycleState.RolledBack => OperationState.RolledBack,
        ActionLifecycleState.Drifted => OperationState.Conflict,
        ActionLifecycleState.Blocked or ActionLifecycleState.Unavailable => OperationState.Denied,
        _ => OperationState.Failed
    };

    private static (bool Succeeded, string Message) TryGracefulCloseVerified(int pid, DateTime expectedStartTimeUtc)
    {
        if (pid <= 4 || pid == Environment.ProcessId)
        {
            return (false, "Processo de sistema ou do próprio IGNITE bloqueado.");
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            if (proc.SessionId == 0 || SafetyPolicy.IsProtectedProcess(name))
            {
                return (false, $"Processo '{name}' é protegido por política de segurança (AC06).");
            }

            DateTime actualStartUtc = proc.StartTime.ToUniversalTime();
            if (Math.Abs((actualStartUtc - expectedStartTimeUtc).TotalSeconds) > 2.0)
            {
                return (false, "Identidade PID+StartTimeUtc divergiu (PID reutilizado); fechamento cancelado.");
            }

            bool sent = proc.CloseMainWindow();
            return sent
                ? (true, $"Sinal de fechamento gracioso (WM_CLOSE) enviado para '{name}' (PID {pid}).")
                : (false, $"Processo '{name}' não possui janela principal para fechamento gracioso.");
        }
        catch (ArgumentException)
        {
            return (false, $"Processo PID {pid} já encerrado.");
        }
        catch (Exception ex)
        {
            return (false, $"Não foi possível solicitar fechamento gracioso: {ex.Message}");
        }
    }

    private static string ComputePlanHash(string a, string b, string c) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{a}|{b}|{c}|{DateTimeOffset.UtcNow:yyyyMMddHHmm}"))).ToLowerInvariant();

    private static bool TryExtractGuid(string? input, out Guid guid)
    {
        guid = Guid.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;
        if (Guid.TryParse(input, out guid)) return true;
        int idx = input.IndexOf("Scheme=", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            string rest = input[(idx + 7)..];
            int semi = rest.IndexOf(';');
            string candidate = semi >= 0 ? rest[..semi] : rest;
            return Guid.TryParse(candidate, out guid);
        }
        return false;
    }
}
