namespace Nexcore.Core.Contracts;

/// <summary>
/// Faithful 1:1 C# port of IGNITE 6.0 normative contracts from reference/contracts60.py
/// (AC213–AC245, DR6-01..08, SRC6-01..17).
/// Pure, deterministic, fail-closed domain rules.
/// </summary>
public sealed record ServiceContractModel(
    string Id,
    string Start,
    string Desired,
    bool Native = true,
    bool Known = true,
    bool Allowed = true,
    bool Homologated = true,
    bool DependencySafe = true,
    bool FeatureUnused = true,
    bool PolicyOk = true,
    bool Active = false)
{
    public bool IsEligible =>
        Native && Known && Allowed && Homologated && DependencySafe && FeatureUnused && PolicyOk
        && !Active
        && !string.Equals(Start, Desired, StringComparison.OrdinalIgnoreCase)
        && !string.Equals(Start, "Disabled", StringComparison.OrdinalIgnoreCase)
        && (string.Equals(Desired, "Manual", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Desired, "Disabled", StringComparison.OrdinalIgnoreCase));
}

public static class Ignite60Contracts
{
    public static IReadOnlySet<string> ComputeServiceSelection(
        IReadOnlyList<ServiceContractModel> rows,
        IEnumerable<string>? previous = null,
        IEnumerable<string>? excluded = null,
        bool selectAll = false,
        IEnumerable<string>? visible = null)
    {
        var eligibleIds = new HashSet<string>(
            rows.Where(r => r.IsEligible).Select(r => r.Id),
            StringComparer.OrdinalIgnoreCase);

        var scope = visible is null
            ? new HashSet<string>(eligibleIds, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(eligibleIds.Intersect(visible, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

        var output = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (previous is not null)
        {
            foreach (string id in previous)
            {
                if (eligibleIds.Contains(id)) output.Add(id);
            }
        }

        if (selectAll)
        {
            foreach (string id in scope) output.Add(id);
        }

        if (excluded is not null)
        {
            foreach (string id in excluded) output.Remove(id);
        }

        return output;
    }

    public static IReadOnlySet<string> ToggleServiceSelection(
        IReadOnlyList<ServiceContractModel> rows,
        IEnumerable<string> selected,
        string id,
        bool isChecked)
    {
        var eligibleIds = new HashSet<string>(
            rows.Where(r => r.IsEligible).Select(r => r.Id),
            StringComparer.OrdinalIgnoreCase);

        var result = new HashSet<string>(
            selected.Where(s => eligibleIds.Contains(s)),
            StringComparer.OrdinalIgnoreCase);

        if (!eligibleIds.Contains(id))
            return result;

        if (isChecked) result.Add(id);
        else result.Remove(id);

        return result;
    }

    public static bool CanApplyServiceMutation(
        ServiceContractModel service,
        IReadOnlySet<string> selected,
        bool consent,
        long planGeneration,
        long observedGeneration,
        bool r2Consent = false)
    {
        bool needsR2 = string.Equals(service.Desired, "Disabled", StringComparison.OrdinalIgnoreCase);
        return service.IsEligible
            && selected.Contains(service.Id)
            && consent
            && planGeneration == observedGeneration
            && (!needsR2 || r2Consent);
    }

    public static string? ComputeCasServiceRestore(string current, string applied, string original) =>
        string.Equals(current, applied, StringComparison.OrdinalIgnoreCase) ? original : null;

    /// <summary>
    /// Strict IGNITE 6.0 Driver Scan Provider routing (AC239–AC240, DR6-01):
    /// - Default scan NEVER falls back to WUA.
    /// - WUA requires BOTH requested == "wua" AND explicitRequest == true AND wuaAvailable == true.
    /// </summary>
    public static string ResolveDriverScanProvider(
        string requested = "default",
        bool explicitRequest = false,
        bool feedConfigured = false,
        bool feedValid = false,
        bool wuaAvailable = false)
    {
        if (string.Equals(requested, "wua", StringComparison.OrdinalIgnoreCase))
            return explicitRequest && wuaAvailable ? "WUA" : "blocked";
        if (string.Equals(requested, "local", StringComparison.OrdinalIgnoreCase))
            return explicitRequest ? "local_import" : "blocked";
        if (string.Equals(requested, "default", StringComparison.OrdinalIgnoreCase))
            return feedConfigured && feedValid ? "ignite_catalog" : "catalog_unavailable";
        return "blocked";
    }

    public static bool EvaluateFactoryBoostCandidate(
        bool supported,
        bool policy,
        bool thermal,
        bool consent,
        bool homologated,
        bool onAc,
        double? frequencyRequest = null) =>
        supported && policy && thermal && consent && homologated && onAc && frequencyRequest is null;

    public static bool EvaluateHibernateGate(
        bool supported,
        bool restoreKnown,
        bool consent,
        bool policy,
        bool homologated,
        bool automatic = false) =>
        supported && restoreKnown && consent && policy && homologated && !automatic;

    /// <summary>
    /// SvcHostSplitThresholdInKB writes are permanently disallowed in production builds (AC235–AC236).
    /// </summary>
    public static bool IsSvcHostWriteAllowed(bool production = true) => false;

    public static double? ComputeHonestProgress(int done, int? total, int verified, bool terminal)
    {
        if (!total.HasValue || total.Value <= 0)
            return null;
        if (verified < 0 || done < verified || done > total.Value)
            return null;
        if (done < total.Value || terminal)
            return System.Math.Round(100.0 * done / total.Value, 1);
        return null;
    }

    public static string ResolveViewportMode(double widthDip) =>
        widthDip >= 1200.0 ? "expanded"
        : widthDip >= 960.0 ? "compact"
        : "stacked";
}
