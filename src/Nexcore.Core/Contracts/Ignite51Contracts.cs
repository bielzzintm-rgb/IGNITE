namespace Nexcore.Core.Contracts;

/// <summary>
/// Capability state of the independent ClamAV security engine (AC131, AC136, contracts51.py).
/// Independent of Windows Defender presence or status.
/// </summary>
public enum SecurityEngineCapabilityState
{
    Blocked,
    Limited,
    Ready
}

/// <summary>
/// Faithful scan result classification (AC116, AC137, contracts51.py).
/// Exit code 0 never alone proves clean unless complete, untruncated, correlated, 0 skips, 0 errors, 0 findings.
/// </summary>
public enum SecurityScanOutcomeKind
{
    NoDetectionsInScope,
    Detections,
    Partial,
    Inconclusive
}

/// <summary>
/// Quarantine vault transaction states (AC140-AC144, contracts51.py).
/// </summary>
public enum QuarantineTransactionState
{
    Prepared,
    Blocked,
    Copied,
    IsolatedVerified,
    Partial,
    Inconclusive,
    Purged
}

/// <summary>
/// Lifecycle states for the machine-global heavy maintenance queue (AC126, AC127, AC149).
/// </summary>
public enum MaintenanceJobState
{
    Planned,
    AwaitingConsent,
    Queued,
    Running,
    CancellationRequested,
    AwaitingReboot,
    CompletedVerified,
    Partial,
    Failed,
    Inconclusive,
    Blocked,
    Cancelled,
    Interrupted
}

public sealed record ClamAvEngineCapabilityInput(
    bool PackageVerified,
    bool LicenseApproved,
    bool RidSupported,
    bool SupportedVersion,
    bool DbValid,
    double DbAgeHours,
    bool DefenderActive);

public sealed record ScanClassificationInput(
    int ExitCode,
    int FindingsCount,
    int ErrorsCount,
    int SkippedCount,
    bool Completed,
    bool Truncated,
    bool Correlated);

/// <summary>
/// All 10 mandatory pre-quarantine file identity &amp; safety checks (AC140, AC141, contracts51.py).
/// </summary>
public sealed record QuarantineIdentityChecks(
    bool LocalRegularFile,
    bool AuthorizedScope,
    bool HandleIdentity,
    bool Hash,
    bool NotActive,
    bool NoProtectedFile,
    bool NoReparse,
    bool NoHardlink,
    bool NoAds,
    bool NoUnc)
{
    public bool AllPassed =>
        LocalRegularFile &&
        AuthorizedScope &&
        HandleIdentity &&
        Hash &&
        NotActive &&
        NoProtectedFile &&
        NoReparse &&
        NoHardlink &&
        NoAds &&
        NoUnc;

    public IReadOnlyList<string> FailedChecks()
    {
        var failed = new List<string>();
        if (!LocalRegularFile) failed.Add("local_regular_file");
        if (!AuthorizedScope) failed.Add("authorized_scope");
        if (!HandleIdentity) failed.Add("handle_identity");
        if (!Hash) failed.Add("hash");
        if (!NotActive) failed.Add("not_active");
        if (!NoProtectedFile) failed.Add("no_protected_file");
        if (!NoReparse) failed.Add("no_reparse");
        if (!NoHardlink) failed.Add("no_hardlink");
        if (!NoAds) failed.Add("no_ADS");
        if (!NoUnc) failed.Add("no_UNC");
        return failed;
    }
}

public sealed record QuarantineTransactionInput(
    bool GateOk,
    bool JournalWritten,
    bool EncryptedCopied,
    bool HashVerified,
    bool DurableFlush,
    bool IdentityRevalidated,
    bool SafeHandleUsed,
    bool OriginalRemoved,
    bool ReadbackConfirmed);

public sealed record QuarantineTransactionOutcome(
    QuarantineTransactionState State,
    bool VaultHasCopy,
    string ReasonCode);

public sealed record HeavyMaintenanceGateInput(
    bool Manual,
    bool Authorized,
    bool ConflictActive,
    bool DuringBoot,
    bool InOneClick,
    bool SevereInfectionActive);

public sealed record EnginePackageGateInput(
    bool VerifiedSignedManifest,
    bool OfficialOrigin,
    bool PinnedDigest,
    bool SupportedVersion,
    bool SupportedRid,
    bool LicenseApproval,
    bool SbomRecorded,
    bool SecureStaging);

/// <summary>
/// Normative IGNITE 5.1 contract evaluator (exact 1:1 C# port of reference/contracts51.py).
/// All gates fail closed and preserve strict independence between ClamAV and Windows Defender.
/// </summary>
public static class Ignite51Contracts
{
    public const double MaxFreshDbAgeHours = 48.0;

    /// <summary>
    /// Evaluates ClamAV engine readiness independent of Windows Defender state (AC131, AC136).
    /// Missing/invalid DB => Blocked; valid DB &gt; 48h => Limited (read-only scan with stale warning, quarantine blocked);
    /// valid DB 0..48h => Ready.
    /// </summary>
    public static SecurityEngineCapabilityState EvaluateEngineCapability(ClamAvEngineCapabilityInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.PackageVerified ||
            !input.LicenseApproved ||
            !input.RidSupported ||
            !input.SupportedVersion ||
            !input.DbValid ||
            double.IsNaN(input.DbAgeHours) ||
            double.IsInfinity(input.DbAgeHours) ||
            input.DbAgeHours < 0.0)
        {
            return SecurityEngineCapabilityState.Blocked;
        }

        if (input.DbAgeHours > MaxFreshDbAgeHours)
        {
            return SecurityEngineCapabilityState.Limited;
        }

        return SecurityEngineCapabilityState.Ready;
    }

    /// <summary>
    /// Classifies ClamAV scan output faithfully (AC116, AC137).
    /// Never reports clean when incomplete, truncated, uncorrelated, errored, or skipped.
    /// </summary>
    public static SecurityScanOutcomeKind ClassifyScanStatus(ScanClassificationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.Completed || input.Truncated || !input.Correlated ||
            input.ExitCode is not (0 or 1 or 2) ||
            input.FindingsCount < 0 || input.ErrorsCount < 0 || input.SkippedCount < 0)
        {
            return SecurityScanOutcomeKind.Inconclusive;
        }

        if (input.ExitCode == 1 && input.FindingsCount == 0)
        {
            return SecurityScanOutcomeKind.Inconclusive;
        }

        if (input.ExitCode == 2 || input.ErrorsCount > 0 || input.SkippedCount > 0)
        {
            return input.FindingsCount > 0
                ? SecurityScanOutcomeKind.Partial
                : SecurityScanOutcomeKind.Inconclusive;
        }

        if (input.ExitCode == 0 && input.FindingsCount > 0)
        {
            return SecurityScanOutcomeKind.Inconclusive;
        }

        if (input.ExitCode == 1 && input.FindingsCount > 0)
        {
            return SecurityScanOutcomeKind.Detections;
        }

        if (input.ExitCode == 0 && input.FindingsCount == 0)
        {
            return SecurityScanOutcomeKind.NoDetectionsInScope;
        }

        return SecurityScanOutcomeKind.Inconclusive;
    }

    /// <summary>
    /// Gate for isolating a confirmed ClamAV finding into the IGNITE Quarantine Vault (AC136, AC140, AC141).
    /// Requires Engine == Ready (DB &lt;= 48h), confirmed detection, explicit per-item consent, and ALL 10 identity checks.
    /// </summary>
    public static bool EvaluateQuarantineGate(
        SecurityEngineCapabilityState engineState,
        bool confirmedDetection,
        bool explicitItemConsent,
        QuarantineIdentityChecks identityChecks)
    {
        ArgumentNullException.ThrowIfNull(identityChecks);
        return engineState == SecurityEngineCapabilityState.Ready
            && confirmedDetection
            && explicitItemConsent
            && identityChecks.AllPassed;
    }

    /// <summary>
    /// Evaluates the transactional quarantine outcome after each durability boundary (AC142, AC143).
    /// Fails closed before removing the original if journal, encryption, hash verify, durable flush,
    /// identity revalidation, or safe handle fails.
    /// </summary>
    public static QuarantineTransactionOutcome EvaluateQuarantineTransaction(QuarantineTransactionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.GateOk)
        {
            return new QuarantineTransactionOutcome(QuarantineTransactionState.Blocked, false, "QUARANTINE_GATE_DENIED");
        }

        if (!input.JournalWritten ||
            !input.EncryptedCopied ||
            !input.HashVerified ||
            !input.DurableFlush ||
            !input.IdentityRevalidated ||
            !input.SafeHandleUsed)
        {
            return new QuarantineTransactionOutcome(QuarantineTransactionState.Blocked, false, "PRE_REMOVAL_SAFETY_FAILED");
        }

        if (!input.OriginalRemoved)
        {
            return new QuarantineTransactionOutcome(QuarantineTransactionState.Partial, true, "ORIGINAL_REMOVAL_FAILED");
        }

        if (!input.ReadbackConfirmed)
        {
            return new QuarantineTransactionOutcome(QuarantineTransactionState.Inconclusive, true, "POST_REMOVAL_READBACK_INCONCLUSIVE");
        }

        return new QuarantineTransactionOutcome(QuarantineTransactionState.IsolatedVerified, true, "ISOLATED_VERIFIED");
    }

    /// <summary>
    /// Machine-global heavy maintenance gate (AC126, AC127, AC149).
    /// Heavy scans/repairs/updates are strictly manual, authorized, and blocked during conflicts,
    /// startup/boot, one-click optimization, or active severe infection.
    /// </summary>
    public static bool EvaluateHeavyMaintenanceGate(HeavyMaintenanceGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Manual
            && input.Authorized
            && !input.ConflictActive
            && !input.DuringBoot
            && !input.InOneClick
            && !input.SevereInfectionActive;
    }

    /// <summary>
    /// Enforces official Microsoft repair order: DISM RestoreHealth verified BEFORE SFC /scannow (AC120, AC148).
    /// </summary>
    public static string EvaluateRepairNextStep(bool dismVerified, bool sfcEligible) =>
        dismVerified && sfcEligible ? "sfc" : "blocked";

    /// <summary>
    /// Engine package supply-chain gate (AC134, AC135, AC150).
    /// All 8 supply-chain and legal/staging checks must pass before installing/updating an external engine.
    /// </summary>
    public static bool EvaluateEnginePackageGate(EnginePackageGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.VerifiedSignedManifest
            && input.OfficialOrigin
            && input.PinnedDigest
            && input.SupportedVersion
            && input.SupportedRid
            && input.LicenseApproval
            && input.SbomRecorded
            && input.SecureStaging;
    }

    /// <summary>
    /// Forbidden CLI flags for isolated ClamAV execution (AC138, H-01, L-01).
    /// </summary>
    public static bool ContainsForbiddenClamAvFlag(IEnumerable<string?> args)
    {
        foreach (string? raw in args)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            string a = raw.Trim();
            if (a.Contains("--remove", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("--move", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("--copy", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("--bell", StringComparison.OrdinalIgnoreCase) ||
                a.Contains('&') ||
                a.Contains('|') ||
                a.Contains(';') ||
                a.Contains('`') ||
                a.Contains('>') ||
                a.Contains('<') ||
                a.Contains('\r') ||
                a.Contains('\n') ||
                a.Contains('\0'))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Forbidden DISM flags for Component Store cleanup (AC125 — /ResetBase is strictly forbidden, H-01).
    /// </summary>
    public static bool ContainsForbiddenDismCleanupFlag(IEnumerable<string?> args)
    {
        foreach (string? raw in args)
        {
            if (string.IsNullOrEmpty(raw)) continue;
            string a = raw.Trim();
            if (a.Contains("resetbase", StringComparison.OrdinalIgnoreCase) ||
                a.Contains("spsuperseded", StringComparison.OrdinalIgnoreCase) ||
                a.Contains('&') ||
                a.Contains('|') ||
                a.Contains(';') ||
                a.Contains('\r') ||
                a.Contains('\n') ||
                a.Contains('\0'))
            {
                return true;
            }
        }
        return false;
    }
}
