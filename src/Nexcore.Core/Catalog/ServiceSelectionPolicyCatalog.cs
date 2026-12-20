using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nexcore.Core.Catalog;

/// <summary>
/// IGNITE 6.0.1 (B08) Single Central Versioned Service Policy Authority shared by BOTH Desktop UI and Ignite.AdminBroker.
/// Strictly loads catalog/service_selection_policy.json (deny-by-default: default_services_write_allowlist)
/// and catalog/service_candidates_60.json (30 discovery hints — NEVER treated as write authorization!).
/// </summary>
public sealed class ServiceSelectionPolicyCatalog
{
    private const long MaxFileBytes = 2 * 1024 * 1024;

    public string PolicySha256 { get; }
    public bool LoadedFromCatalog { get; }
    public bool NoEnableOnNoop { get; }
    public bool NeverStopActiveAutomatically { get; }
    public bool PreviewFrozen { get; }
    public string NativeManualRisk { get; }
    public string NativeDisableRisk { get; }
    public IReadOnlySet<string> DefaultWriteAllowlist { get; }
    public IReadOnlySet<string> BlockedStates { get; }
    public IReadOnlyDictionary<string, ServiceHintEntry> DiscoveryHints { get; }

    private ServiceSelectionPolicyCatalog(
        string policySha256,
        bool loadedFromCatalog,
        bool noEnableOnNoop,
        bool neverStopActiveAutomatically,
        bool previewFrozen,
        string nativeManualRisk,
        string nativeDisableRisk,
        IReadOnlySet<string> defaultWriteAllowlist,
        IReadOnlySet<string> blockedStates,
        IReadOnlyDictionary<string, ServiceHintEntry> discoveryHints)
    {
        PolicySha256 = policySha256;
        LoadedFromCatalog = loadedFromCatalog;
        NoEnableOnNoop = noEnableOnNoop;
        NeverStopActiveAutomatically = neverStopActiveAutomatically;
        PreviewFrozen = previewFrozen;
        NativeManualRisk = nativeManualRisk;
        NativeDisableRisk = nativeDisableRisk;
        DefaultWriteAllowlist = defaultWriteAllowlist;
        BlockedStates = blockedStates;
        DiscoveryHints = discoveryHints;
    }

    /// <summary>
    /// Deny-by-default: a service is authorized for write ONLY if explicitly present in the loaded versioned allowlist
    /// (and never solely because it appears in the 30 discovery hints of service_candidates_60.json).
    /// </summary>
    public bool IsAuthorizedForWrite(string? serviceName) =>
        !string.IsNullOrWhiteSpace(serviceName)
        && DefaultWriteAllowlist.Contains(serviceName.Trim());

    public static ServiceSelectionPolicyCatalog LoadFromCatalogOrFailClosed(string? baseDirectory = null)
    {
        var hintsCatalog = PlainLanguageAndHintsCatalog.LoadFromCatalogOrFallback(baseDirectory);
        string? catalogDir = ResolveCatalogDirectory(baseDirectory);

        var defaultBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "protected", "unknown", "already_desired", "absent",
            "in_use", "policy_managed", "dependency_unknown", "not_homologated"
        };

        if (catalogDir is null)
        {
            return new ServiceSelectionPolicyCatalog(
                "FAIL_CLOSED_NO_CATALOG",
                loadedFromCatalog: false,
                noEnableOnNoop: true,
                neverStopActiveAutomatically: true,
                previewFrozen: true,
                nativeManualRisk: "R1",
                nativeDisableRisk: "R2",
                defaultWriteAllowlist: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                blockedStates: defaultBlocked,
                discoveryHints: hintsCatalog.ServiceHints);
        }

        string policyPath = Path.Combine(catalogDir, "service_selection_policy.json");
        if (!File.Exists(policyPath)
            || new FileInfo(policyPath).Length > MaxFileBytes
            || File.GetAttributes(policyPath).HasFlag(FileAttributes.ReparsePoint)
            || new DirectoryInfo(catalogDir).Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new ServiceSelectionPolicyCatalog(
                "FAIL_CLOSED_MISSING_POLICY",
                loadedFromCatalog: false,
                noEnableOnNoop: true,
                neverStopActiveAutomatically: true,
                previewFrozen: true,
                nativeManualRisk: "R1",
                nativeDisableRisk: "R2",
                defaultWriteAllowlist: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                blockedStates: defaultBlocked,
                discoveryHints: hintsCatalog.ServiceHints);
        }

        try
        {
            byte[] raw = File.ReadAllBytes(policyPath);
            string sha = Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;

            var allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("default_services_write_allowlist", out var al) && al.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in al.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        allowlist.Add(item.GetString()!.Trim());
                }
            }

            var blocked = new HashSet<string>(defaultBlocked, StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("blocked_states", out var bl) && bl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in bl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        blocked.Add(item.GetString()!.Trim());
                }
            }

            bool noEnable = !root.TryGetProperty("no_enable_on_noop", out var ne) || ne.ValueKind != JsonValueKind.False;
            bool neverStop = !root.TryGetProperty("never_stop_active_automatically", out var ns) || ns.ValueKind != JsonValueKind.False;
            bool frozen = !root.TryGetProperty("preview_frozen", out var pf) || pf.ValueKind != JsonValueKind.False;
            string manualRisk = root.TryGetProperty("native_manual_risk", out var mr) && mr.ValueKind == JsonValueKind.String ? mr.GetString() ?? "R1" : "R1";
            string disableRisk = root.TryGetProperty("native_disable_risk", out var dr) && dr.ValueKind == JsonValueKind.String ? dr.GetString() ?? "R2" : "R2";

            return new ServiceSelectionPolicyCatalog(
                sha,
                loadedFromCatalog: true,
                noEnableOnNoop: noEnable,
                neverStopActiveAutomatically: neverStop,
                previewFrozen: frozen,
                nativeManualRisk: manualRisk,
                nativeDisableRisk: disableRisk,
                defaultWriteAllowlist: allowlist,
                blockedStates: blocked,
                discoveryHints: hintsCatalog.ServiceHints);
        }
        catch
        {
            return new ServiceSelectionPolicyCatalog(
                "FAIL_CLOSED_PARSE_ERROR",
                loadedFromCatalog: false,
                noEnableOnNoop: true,
                neverStopActiveAutomatically: true,
                previewFrozen: true,
                nativeManualRisk: "R1",
                nativeDisableRisk: "R2",
                defaultWriteAllowlist: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                blockedStates: defaultBlocked,
                discoveryHints: hintsCatalog.ServiceHints);
        }
    }

    /// <summary>
    /// Creates an explicit, test-only or homologated policy instance with a specified allowlist.
    /// Production code uses LoadFromCatalogOrFailClosed() directly.
    /// </summary>
    public static ServiceSelectionPolicyCatalog CreateExplicit(
        IEnumerable<string> approvedServiceNames,
        IReadOnlyDictionary<string, ServiceHintEntry>? hints = null)
    {
        var set = new HashSet<string>(
            approvedServiceNames.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()),
            StringComparer.OrdinalIgnoreCase);
        string sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", set.OrderBy(s => s, StringComparer.OrdinalIgnoreCase))))).ToLowerInvariant();
        return new ServiceSelectionPolicyCatalog(
            sha,
            loadedFromCatalog: true,
            noEnableOnNoop: true,
            neverStopActiveAutomatically: true,
            previewFrozen: true,
            nativeManualRisk: "R1",
            nativeDisableRisk: "R2",
            defaultWriteAllowlist: set,
            blockedStates: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "protected", "unknown", "already_desired", "absent",
                "in_use", "policy_managed", "dependency_unknown", "not_homologated"
            },
            discoveryHints: hints ?? new Dictionary<string, ServiceHintEntry>(StringComparer.OrdinalIgnoreCase));
    }

    private static string? ResolveCatalogDirectory(string? baseDirectory)
    {
        string start = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dir = new DirectoryInfo(start);
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir.FullName, "catalog");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "service_selection_policy.json")))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
