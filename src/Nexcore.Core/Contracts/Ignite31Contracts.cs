namespace Nexcore.Core.Contracts;

/// <summary>
/// Production domain contracts faithfully aligned with reference/Contracts31/Contracts.cs (IGNITE 3.1, AC61-AC71).
/// </summary>
public enum DriverClassification
{
    Unknown,
    NotPresent,
    MissingDriver,
    NotConfigured,
    DeviceProblem,
    NoProblemReported
}

public enum DriverOfferState
{
    NotScanned,
    OfferAvailable,
    NoOfferFromCurrentSource,
    Ambiguous,
    Managed,
    Blocked,
    Offline
}

public enum AppRemovalState
{
    Unknown,
    Protected,
    Managed,
    ModifyOnly,
    Removable
}

public sealed record PnpDeviceObservation(
    bool? Present,
    bool StatusValid,
    bool? HasProblem,
    uint? ProblemCode);

public sealed record ProcessSnapshotPoint(int Pid, long? StartUtcTicks, long? CpuTicks);

public sealed record ProcessWindowCounts(
    int TotalObserved,
    int CpuObserved,
    int IdleInWindow,
    int Unknown);

public sealed record DebloatCandidateItem(
    string Id,
    string DisplayName,
    string GroupName,
    string Scope,
    RiskLevel Risk,
    bool Eligible,
    bool Protected,
    bool ScopeMatches,
    string SourceRef,
    string StatusReason);

public sealed record MaximumPowerCapability(
    bool AcMains,
    bool OemPermits,
    bool Homologated,
    bool KnownLimits,
    bool NoConflict,
    bool MinSupports100,
    bool MaxSupports100,
    bool EppSupports0,
    bool JournalReady);

public static class IgnitePolicyContracts
{
    public static DriverClassification ClassifyDriver(PnpDeviceObservation input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Present is false) return DriverClassification.NotPresent;
        if (input.Present is not true || !input.StatusValid || input.HasProblem is null) return DriverClassification.Unknown;
        if (input.HasProblem is false) return DriverClassification.NoProblemReported;

        return input.ProblemCode switch
        {
            28 => DriverClassification.MissingDriver,
            1 => DriverClassification.NotConfigured,
            null or 0 => DriverClassification.Unknown,
            _ => DriverClassification.DeviceProblem
        };
    }

    public static DriverOfferState ClassifyDriverOffer(bool online, int offerCount, bool verifiedMatch, bool managed = false)
    {
        if (managed) return DriverOfferState.Managed;
        if (!online) return DriverOfferState.Offline;
        if (offerCount <= 0) return DriverOfferState.NoOfferFromCurrentSource;
        if (offerCount != 1 || !verifiedMatch) return DriverOfferState.Ambiguous;
        return DriverOfferState.OfferAvailable;
    }

    public static ProcessWindowCounts CalculateProcessWindow(
        IReadOnlyList<ProcessSnapshotPoint> before,
        IReadOnlyList<ProcessSnapshotPoint> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var prev = before.GroupBy(x => x.Pid).ToDictionary(g => g.Key, g => g.ToArray());
        if (after.Select(x => x.Pid).Distinct().Count() != after.Count)
        {
            throw new ArgumentException("Duplicate PID in snapshot.", nameof(after));
        }

        int active = 0, idle = 0, unknown = 0;
        foreach (var a in after)
        {
            if (!prev.TryGetValue(a.Pid, out var group) || group.Length != 1 ||
                a.StartUtcTicks is null || a.CpuTicks is null ||
                group[0].StartUtcTicks is null || group[0].CpuTicks is null ||
                a.StartUtcTicks != group[0].StartUtcTicks ||
                a.CpuTicks.Value < group[0].CpuTicks.GetValueOrDefault())
            {
                unknown++;
            }
            else if (a.CpuTicks.Value > group[0].CpuTicks.GetValueOrDefault())
            {
                active++;
            }
            else
            {
                idle++;
            }
        }

        return new ProcessWindowCounts(after.Count, active, idle, unknown);
    }

    public static IReadOnlyList<string> SelectAllEligible(
        IEnumerable<DebloatCandidateItem> items,
        IReadOnlySet<string> manualExclusions)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(manualExclusions);

        var rows = items.ToArray();
        if (rows.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != rows.Length)
        {
            throw new ArgumentException("Duplicate debloat candidate identity.", nameof(items));
        }

        return rows
            .Where(x => x.Eligible && !x.Protected && x.ScopeMatches && !manualExclusions.Contains(x.Id))
            .Select(x => x.Id)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public static AppRemovalState ClassifyAppRemoval(
        bool protectedComponent,
        bool managed,
        bool? officialRemoval,
        bool? modifyOnly)
    {
        if (protectedComponent) return AppRemovalState.Protected;
        if (managed) return AppRemovalState.Managed;
        if (officialRemoval is true) return AppRemovalState.Removable;
        if (officialRemoval is false && modifyOnly is true) return AppRemovalState.ModifyOnly;
        return AppRemovalState.Unknown;
    }

    /// <summary>
    /// Preview-only contract for Maximum AC power profile (AC63, AC65): never includes CPMINCORES parking.
    /// </summary>
    public static IReadOnlyDictionary<string, uint>? BuildMaximumAcPreview(MaximumPowerCapability capability)
    {
        ArgumentNullException.ThrowIfNull(capability);
        if (!capability.AcMains || !capability.OemPermits || !capability.Homologated ||
            !capability.KnownLimits || !capability.NoConflict || !capability.MinSupports100 ||
            !capability.MaxSupports100 || !capability.EppSupports0 || !capability.JournalReady)
        {
            return null;
        }

        return new Dictionary<string, uint>(StringComparer.Ordinal)
        {
            ["PROCTHROTTLEMIN"] = 100,
            ["PROCTHROTTLEMAX"] = 100,
            ["PERFEPP"] = 0
        };
    }

    /// <summary>
    /// Work-unit progress contract (AC55, flow_contract.json): indeterminate when total is null; capped at 99% until terminal.
    /// </summary>
    public static int? CalculateWorkUnitProgress(int completedUnits, int? totalUnits, bool isTerminal = false)
    {
        if (totalUnits is null) return null;
        if (totalUnits <= 0 || completedUnits < 0 || completedUnits > totalUnits)
        {
            throw new ArgumentOutOfRangeException(nameof(completedUnits), "Invalid work unit bounds.");
        }

        long raw = 100L * completedUnits / totalUnits.Value;
        return (int)System.Math.Min(isTerminal ? 100L : 99L, raw);
    }
}
