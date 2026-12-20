using System.Security.Cryptography;
using System.Text;
using Nexcore.Core.Contracts;

namespace Nexcore.Recovery;

public sealed record RecoverySnapshot(
    string SnapshotId,
    Guid CorrelationId,
    string ActionId,
    string Scope,
    string? UserSid,
    string ProviderVersion,
    bool ExistedBefore,
    string ValueType,
    string? PreviousValue,
    string? AppliedValue,
    RollbackKind RollbackKind,
    DateTimeOffset CreatedUtc,
    string IntegritySha256)
{
    public static RecoverySnapshot Create(
        Guid correlationId,
        string actionId,
        string scope,
        string? userSid,
        string providerVersion,
        bool existedBefore,
        string valueType,
        string? previousValue,
        string? appliedValue,
        RollbackKind rollbackKind,
        DateTimeOffset? createdUtc = null)
    {
        string id = $"snap-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var ts = createdUtc ?? DateTimeOffset.UtcNow;
        string hash = ComputeIntegrity(id, correlationId, actionId, scope, userSid, providerVersion, existedBefore, valueType, previousValue, appliedValue, rollbackKind, ts);
        return new RecoverySnapshot(id, correlationId, actionId, scope, userSid, providerVersion, existedBefore, valueType, previousValue, appliedValue, rollbackKind, ts, hash);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(SnapshotId, CorrelationId, ActionId, Scope, UserSid, ProviderVersion, ExistedBefore, ValueType, PreviousValue, AppliedValue, RollbackKind, CreatedUtc),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string id, Guid correlationId, string actionId, string scope, string? userSid,
        string providerVersion, bool existedBefore, string valueType, string? previousValue,
        string? appliedValue, RollbackKind rollbackKind, DateTimeOffset createdUtc)
    {
        string payload = string.Join("|",
            id, correlationId.ToString("D"), actionId, scope, userSid ?? "",
            providerVersion, existedBefore ? "1" : "0", valueType,
            previousValue ?? "<NULL>", appliedValue ?? "<NULL>", rollbackKind.ToString(),
            createdUtc.ToUnixTimeMilliseconds().ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

public sealed record JournalEntry(
    long SequenceId,
    Guid CorrelationId,
    string ActionId,
    OperationState State,
    string? SnapshotId,
    string Summary,
    DateTimeOffset TimestampUtc,
    string IntegritySha256)
{
    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(CorrelationId, ActionId, State, SnapshotId, Summary, TimestampUtc),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        Guid correlationId, string actionId, OperationState state,
        string? snapshotId, string summary, DateTimeOffset timestampUtc)
    {
        string payload = string.Join("|",
            correlationId.ToString("D"), actionId, state.ToString(),
            snapshotId ?? "", summary, timestampUtc.ToUnixTimeMilliseconds().ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

public sealed record IntegrityCheckReport(
    bool IsHealthy,
    int TotalSnapshots,
    int CorruptedSnapshots,
    int TotalJournalEntries,
    int CorruptedJournalEntries,
    int InterruptedOperations,
    string? ErrorMessage);

public sealed record RollbackOutcome(
    string SnapshotId,
    OperationState FinalState,
    bool Succeeded,
    string Message);

/// <summary>
/// Persistent IGNITE 4.0 Action Ledger entry tracking real execution, independent readback,
/// durability across reboot, drift detection, ownership, and failure count (Prompt Section 3.3).
/// </summary>
public sealed record ActionLedgerEntry(
    string LedgerKey,
    string ActionId,
    string Scope,
    string TargetKey,
    string? UserSid,
    string HardwareFingerprint,
    string CapabilityState,
    string PlanHash,
    DateTimeOffset ConsentUtc,
    string? BeforeValue,
    string? AfterValue,
    ActionDurability Durability,
    ActionLifecycleState LifecycleState,
    DateTimeOffset LastReadbackUtc,
    string Owner,
    string? LastKnownGood,
    int FailureCount,
    string? SnapshotId,
    string IntegritySha256)
{
    public static ActionLedgerEntry Create(
        string actionId,
        string scope,
        string targetKey,
        string? userSid,
        string hardwareFingerprint,
        string capabilityState,
        string planHash,
        DateTimeOffset consentUtc,
        string? beforeValue,
        string? afterValue,
        ActionDurability durability,
        ActionLifecycleState lifecycleState,
        string owner,
        string? lastKnownGood,
        int failureCount,
        string? snapshotId,
        DateTimeOffset? lastReadbackUtc = null)
    {
        var readback = lastReadbackUtc ?? DateTimeOffset.UtcNow;
        string key = $"{actionId}::{scope}::{targetKey}";
        string hash = ComputeIntegrity(
            key, actionId, scope, targetKey, userSid, hardwareFingerprint, capabilityState,
            planHash, consentUtc, beforeValue, afterValue, durability, lifecycleState,
            readback, owner, lastKnownGood, failureCount, snapshotId);
        return new ActionLedgerEntry(
            key, actionId, scope, targetKey, userSid, hardwareFingerprint, capabilityState,
            planHash, consentUtc, beforeValue, afterValue, durability, lifecycleState,
            readback, owner, lastKnownGood, failureCount, snapshotId, hash);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(
                LedgerKey, ActionId, Scope, TargetKey, UserSid, HardwareFingerprint, CapabilityState,
                PlanHash, ConsentUtc, BeforeValue, AfterValue, Durability, LifecycleState,
                LastReadbackUtc, Owner, LastKnownGood, FailureCount, SnapshotId),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string ledgerKey, string actionId, string scope, string targetKey, string? userSid,
        string hardwareFingerprint, string capabilityState, string planHash, DateTimeOffset consentUtc,
        string? beforeValue, string? afterValue, ActionDurability durability, ActionLifecycleState lifecycleState,
        DateTimeOffset lastReadbackUtc, string owner, string? lastKnownGood, int failureCount, string? snapshotId)
    {
        string payload = string.Join("|",
            ledgerKey, actionId, scope, targetKey, userSid ?? "", hardwareFingerprint,
            capabilityState, planHash, consentUtc.ToUnixTimeMilliseconds().ToString(),
            beforeValue ?? "<NULL>", afterValue ?? "<NULL>", durability.ToString(), lifecycleState.ToString(),
            lastReadbackUtc.ToUnixTimeMilliseconds().ToString(), owner, lastKnownGood ?? "<NULL>",
            failureCount.ToString(), snapshotId ?? "");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>
/// Persistent IGNITE 5.1 Quarantine Vault record (AC140-AC144).
/// Exclusive to confirmed ClamAV detections; preserves cryptographic identity, state, and tamper-evident digest.
/// </summary>
public sealed record QuarantineVaultRecord(
    string VaultId,
    string ScanId,
    string EngineName,
    string EngineVersion,
    string DbVersion,
    string DetectionName,
    string OriginalPath,
    string OriginalSha256,
    long OriginalSizeBytes,
    string VaultFilePath,
    string VaultSha256,
    QuarantineTransactionState State,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc,
    string Summary,
    string IntegritySha256)
{
    public static QuarantineVaultRecord Create(
        string scanId,
        string engineName,
        string engineVersion,
        string dbVersion,
        string detectionName,
        string originalPath,
        string originalSha256,
        long originalSizeBytes,
        string vaultFilePath,
        string vaultSha256,
        QuarantineTransactionState state,
        string summary,
        string? existingVaultId = null,
        DateTimeOffset? createdUtc = null,
        DateTimeOffset? updatedUtc = null)
    {
        string id = string.IsNullOrWhiteSpace(existingVaultId)
            ? $"igq-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}"
            : existingVaultId;
        var created = createdUtc ?? DateTimeOffset.UtcNow;
        var updated = updatedUtc ?? created;
        string digest = ComputeIntegrity(
            id, scanId, engineName, engineVersion, dbVersion, detectionName,
            originalPath, originalSha256, originalSizeBytes, vaultFilePath, vaultSha256,
            state, created, updated, summary);
        return new QuarantineVaultRecord(
            id, scanId, engineName, engineVersion, dbVersion, detectionName,
            originalPath, originalSha256, originalSizeBytes, vaultFilePath, vaultSha256,
            state, created, updated, summary, digest);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(
                VaultId, ScanId, EngineName, EngineVersion, DbVersion, DetectionName,
                OriginalPath, OriginalSha256, OriginalSizeBytes, VaultFilePath, VaultSha256,
                State, CreatedUtc, UpdatedUtc, Summary),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string vaultId, string scanId, string engineName, string engineVersion, string dbVersion,
        string detectionName, string originalPath, string originalSha256, long originalSizeBytes,
        string vaultFilePath, string vaultSha256, QuarantineTransactionState state,
        DateTimeOffset createdUtc, DateTimeOffset updatedUtc, string summary)
    {
        string payload = string.Join("|",
            vaultId, scanId, engineName, engineVersion, dbVersion, detectionName,
            originalPath, originalSha256, originalSizeBytes.ToString(),
            vaultFilePath, vaultSha256, state.ToString(),
            createdUtc.ToUnixTimeMilliseconds().ToString(),
            updatedUtc.ToUnixTimeMilliseconds().ToString(),
            summary);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>
/// Persistent IGNITE 5.1 heavy maintenance job journal entry (AC126, AC127, AC149).
/// Supports crash/reboot reconciliation and machine-global queue auditability.
/// </summary>
public sealed record MaintenanceJobRecord(
    string JobId,
    string JobKind,
    string ActionId,
    string Scope,
    MaintenanceJobState State,
    int? ProgressPercent,
    DateTimeOffset StartedUtc,
    DateTimeOffset UpdatedUtc,
    string Summary,
    string IntegritySha256)
{
    public static MaintenanceJobRecord Create(
        string jobKind,
        string actionId,
        string scope,
        MaintenanceJobState state,
        int? progressPercent,
        string summary,
        string? existingJobId = null,
        DateTimeOffset? startedUtc = null,
        DateTimeOffset? updatedUtc = null)
    {
        string id = string.IsNullOrWhiteSpace(existingJobId)
            ? $"job-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}"
            : existingJobId;
        var started = startedUtc ?? DateTimeOffset.UtcNow;
        var updated = updatedUtc ?? started;
        string digest = ComputeIntegrity(id, jobKind, actionId, scope, state, progressPercent, started, updated, summary);
        return new MaintenanceJobRecord(id, jobKind, actionId, scope, state, progressPercent, started, updated, summary, digest);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(JobId, JobKind, ActionId, Scope, State, ProgressPercent, StartedUtc, UpdatedUtc, Summary),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string jobId, string jobKind, string actionId, string scope, MaintenanceJobState state,
        int? progressPercent, DateTimeOffset startedUtc, DateTimeOffset updatedUtc, string summary)
    {
        string payload = string.Join("|",
            jobId, jobKind, actionId, scope, state.ToString(),
            progressPercent.HasValue ? progressPercent.Value.ToString() : "ND",
            startedUtc.ToUnixTimeMilliseconds().ToString(),
            updatedUtc.ToUnixTimeMilliseconds().ToString(),
            summary);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>
/// Persistent IGNITE 5.1.1 / 5.5 per-installation Game Profile (F32, AC165-AC171).
/// Saving a profile NEVER equals runtime execution; auto-activation is OFF by default.
/// </summary>
public sealed record GameProfileRecord(
    string ProfileId,
    string GameName,
    string SourcePlatform,
    string ExecutablePath,
    string ExecutableSha256,
    bool ObserveFps,
    bool ManageBackgroundApps,
    string TargetPriority,
    bool GamePlusLiveMode,
    bool AutoActivateOptIn,
    string CompatibilityState,
    DateTimeOffset UpdatedUtc,
    string IntegritySha256)
{
    public static GameProfileRecord Create(
        string profileId,
        string gameName,
        string sourcePlatform,
        string executablePath,
        string executableSha256,
        bool observeFps,
        bool manageBackgroundApps,
        string targetPriority,
        bool gamePlusLiveMode,
        bool autoActivateOptIn,
        string compatibilityState,
        DateTimeOffset? updatedUtc = null)
    {
        var ts = updatedUtc ?? DateTimeOffset.UtcNow;
        string digest = ComputeIntegrity(
            profileId, gameName, sourcePlatform, executablePath, executableSha256,
            observeFps, manageBackgroundApps, targetPriority, gamePlusLiveMode, autoActivateOptIn,
            compatibilityState, ts);
        return new GameProfileRecord(
            profileId, gameName, sourcePlatform, executablePath, executableSha256,
            observeFps, manageBackgroundApps, targetPriority, gamePlusLiveMode, autoActivateOptIn,
            compatibilityState, ts, digest);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(
                ProfileId, GameName, SourcePlatform, ExecutablePath, ExecutableSha256,
                ObserveFps, ManageBackgroundApps, TargetPriority, GamePlusLiveMode, AutoActivateOptIn,
                CompatibilityState, UpdatedUtc),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string profileId, string gameName, string sourcePlatform, string executablePath, string executableSha256,
        bool observeFps, bool manageBackgroundApps, string targetPriority, bool gamePlusLiveMode, bool autoActivateOptIn,
        string compatibilityState, DateTimeOffset updatedUtc)
    {
        string payload = string.Join("|",
            profileId, gameName, sourcePlatform, executablePath, executableSha256,
            observeFps ? "1" : "0", manageBackgroundApps ? "1" : "0", targetPriority,
            gamePlusLiveMode ? "1" : "0", autoActivateOptIn ? "1" : "0",
            compatibilityState, updatedUtc.ToUnixTimeMilliseconds().ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>
/// Persistent IGNITE 5.1.1 / 5.5 DNS change snapshot for dual-family CAS rollback (F31, AC159-AC162).
/// </summary>
public sealed record DnsChangeRecord(
    string ChangeId,
    string AdapterGuid,
    string AdapterName,
    string Family,
    bool PreviousWasDhcp,
    string PreviousIpv4Servers,
    string PreviousIpv6Servers,
    string AppliedServers,
    string PresetId,
    string State,
    DateTimeOffset TimestampUtc,
    string IntegritySha256)
{
    public static DnsChangeRecord Create(
        string adapterGuid,
        string adapterName,
        string family,
        bool previousWasDhcp,
        string previousIpv4Servers,
        string previousIpv6Servers,
        string appliedServers,
        string presetId,
        string state,
        string? existingId = null,
        DateTimeOffset? timestampUtc = null)
    {
        string id = string.IsNullOrWhiteSpace(existingId)
            ? $"dns-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6]}"
            : existingId;
        var ts = timestampUtc ?? DateTimeOffset.UtcNow;
        string digest = ComputeIntegrity(id, adapterGuid, adapterName, family, previousWasDhcp, previousIpv4Servers, previousIpv6Servers, appliedServers, presetId, state, ts);
        return new DnsChangeRecord(id, adapterGuid, adapterName, family, previousWasDhcp, previousIpv4Servers, previousIpv6Servers, appliedServers, presetId, state, ts, digest);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(ChangeId, AdapterGuid, AdapterName, Family, PreviousWasDhcp, PreviousIpv4Servers, PreviousIpv6Servers, AppliedServers, PresetId, State, TimestampUtc),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string id, string adapterGuid, string adapterName, string family, bool prevDhcp,
        string prevV4, string prevV6, string applied, string presetId, string state, DateTimeOffset ts)
    {
        string payload = string.Join("|",
            id, adapterGuid, adapterName, family, prevDhcp ? "1" : "0",
            prevV4, prevV6, applied, presetId, state, ts.ToUnixTimeMilliseconds().ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}

/// <summary>
/// Persistent IGNITE 5.5 Optional Windows Service Debloat snapshot (DEB-SAFE-04).
/// Captures exact pre-mutation SCM fields so rollback restores ONLY what IGNITE changed.
/// </summary>
public sealed record ServiceDebloatSnapshotRecord(
    string ServiceName,
    string DisplayName,
    int PreviousStartType,
    bool PreviousDelayedAutoStart,
    int AppliedStartType,
    bool AppliedDelayedAutoStart,
    string OsBuild,
    string State,
    DateTimeOffset UpdatedUtc,
    string IntegritySha256)
{
    public static ServiceDebloatSnapshotRecord Create(
        string serviceName,
        string displayName,
        int previousStartType,
        bool previousDelayedAutoStart,
        int appliedStartType,
        bool appliedDelayedAutoStart,
        string osBuild,
        string state,
        DateTimeOffset? updatedUtc = null)
    {
        var ts = updatedUtc ?? DateTimeOffset.UtcNow;
        string digest = ComputeIntegrity(serviceName, displayName, previousStartType, previousDelayedAutoStart, appliedStartType, appliedDelayedAutoStart, osBuild, state, ts);
        return new ServiceDebloatSnapshotRecord(serviceName, displayName, previousStartType, previousDelayedAutoStart, appliedStartType, appliedDelayedAutoStart, osBuild, state, ts, digest);
    }

    public bool VerifyIntegrity() =>
        string.Equals(
            IntegritySha256,
            ComputeIntegrity(ServiceName, DisplayName, PreviousStartType, PreviousDelayedAutoStart, AppliedStartType, AppliedDelayedAutoStart, OsBuild, State, UpdatedUtc),
            StringComparison.OrdinalIgnoreCase);

    public static string ComputeIntegrity(
        string serviceName, string displayName, int prevStart, bool prevDelayed,
        int appliedStart, bool appliedDelayed, string osBuild, string state, DateTimeOffset ts)
    {
        string payload = string.Join("|",
            serviceName, displayName, prevStart.ToString(), prevDelayed ? "1" : "0",
            appliedStart.ToString(), appliedDelayed ? "1" : "0", osBuild, state,
            ts.ToUnixTimeMilliseconds().ToString());
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}
