using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Core.Catalog;

public sealed record RegistryPolicyArea(string Id, string Mode, IReadOnlyList<string> SourceIds);

public sealed record RegistryPolicyDocument(
    int SchemaVersion,
    string DefaultMode,
    IReadOnlyList<RegistryPolicyArea> Areas,
    IReadOnlyList<string> ApprovedWriteKeys)
{
    public bool AllowsWrite(string registryPath) =>
        string.Equals(DefaultMode, "allow_write", StringComparison.OrdinalIgnoreCase) &&
        ApprovedWriteKeys.Any(k => string.Equals(k, registryPath, StringComparison.OrdinalIgnoreCase));
}

public sealed record CatalogLoadResult(
    int SchemaVersion,
    string Status,
    IReadOnlyList<ActionDefinition> Actions,
    IReadOnlyList<string> ValidationErrors)
{
    public bool IsValid => ValidationErrors.Count == 0;
}

public static class CatalogLoader
{
    public static CatalogLoadResult LoadActionsFromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var errors = new List<string>();
        var actions = new List<ActionDefinition>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        int schemaVersion = root.TryGetProperty("schema_version", out var sv) ? sv.GetInt32() : 0;
        string status = root.TryGetProperty("status", out var st) ? st.GetString() ?? "unknown" : "unknown";

        if (!root.TryGetProperty("actions", out var actionsEl) || actionsEl.ValueKind != JsonValueKind.Array)
        {
            errors.Add("Catalog missing 'actions' array.");
            return new CatalogLoadResult(schemaVersion, status, actions, errors);
        }

        foreach (var item in actionsEl.EnumerateArray())
        {
            foreach (var prop in item.EnumerateObject())
            {
                if (SafetyPolicy.ForbiddenCatalogPayloadKeys.Contains(prop.Name))
                {
                    errors.Add($"Forbidden executable payload key '{prop.Name}' found in catalog.");
                }
            }

            string id = item.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                errors.Add("Action entry missing 'id'.");
                continue;
            }

            if (!seenIds.Add(id))
            {
                errors.Add($"Duplicate action id '{id}'.");
                continue;
            }

            string module = item.TryGetProperty("module", out var mEl) ? mEl.GetString() ?? string.Empty : string.Empty;
            string riskRaw = item.TryGetProperty("risk", out var rEl) ? rEl.GetString() ?? "R3" : "R3";
            string modeRaw = item.TryGetProperty("mode", out var mdEl) ? mdEl.GetString() ?? "prohibited" : "prohibited";
            string rollbackRaw = item.TryGetProperty("rollback", out var rbEl) ? rbEl.GetString() ?? "none" : "none";
            string desc = item.TryGetProperty("description", out var dEl) ? dEl.GetString() ?? string.Empty : string.Empty;
            bool approved = item.TryGetProperty("approved", out var apEl) && apEl.GetBoolean();
            bool automatic = item.TryGetProperty("automatic", out var auEl) && auEl.GetBoolean();
            string verification = item.TryGetProperty("verification", out var vEl) ? vEl.GetString() ?? "required" : "required";

            RiskLevel risk = riskRaw.ToUpperInvariant() switch
            {
                "R0" => RiskLevel.R0,
                "R1" => RiskLevel.R1,
                "R2" => RiskLevel.R2,
                _ => RiskLevel.R3
            };

            ActionMode mode = modeRaw.ToLowerInvariant() switch
            {
                "read_only" => ActionMode.ReadOnly,
                "candidate" => ActionMode.Candidate,
                "approved" => ActionMode.Approved,
                _ => ActionMode.Prohibited
            };

            RollbackKind rollback = rollbackRaw.ToLowerInvariant() switch
            {
                "compare_and_swap" => RollbackKind.CompareAndSwap,
                _ => RollbackKind.None
            };

            var sourceIds = ReadStringArray(item, "source_ids");
            var acIds = ReadStringArray(item, "ac_ids");
            var prerequisites = ReadStringArray(item, "prerequisites");

            var def = new ActionDefinition(
                id, module, risk, mode, sourceIds, acIds, rollback, desc, approved, automatic, prerequisites, verification);

            if (SafetyPolicy.IsActionProhibited(def))
            {
                errors.Add($"Action '{id}' violates NEXCORE safety policy (risk={risk}, mode={mode}, rollback={rollback}).");
                continue;
            }

            if (automatic)
            {
                errors.Add($"Action '{id}' cannot be marked automatic by default.");
                continue;
            }

            actions.Add(def);
        }

        return new CatalogLoadResult(schemaVersion, status, actions, errors);
    }

    public static RegistryPolicyDocument LoadRegistryPolicyFromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        int schemaVersion = root.TryGetProperty("schema_version", out var sv) ? sv.GetInt32() : 1;
        string defaultMode = root.TryGetProperty("default", out var dm) ? dm.GetString() ?? "deny_write" : "deny_write";
        var approvedKeys = ReadStringArray(root, "approved_write_keys");

        var areas = new List<RegistryPolicyArea>();
        if (root.TryGetProperty("areas", out var areasEl) && areasEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in areasEl.EnumerateArray())
            {
                string id = a.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
                string mode = a.TryGetProperty("mode", out var mEl) ? mEl.GetString() ?? "deny" : "deny";
                var sources = ReadStringArray(a, "source_ids");
                areas.Add(new RegistryPolicyArea(id, mode, sources));
            }
        }

        return new RegistryPolicyDocument(schemaVersion, defaultMode, areas, approvedKeys);
    }

    private static List<string> ReadStringArray(JsonElement parent, string propertyName)
    {
        var list = new List<string>();
        if (parent.TryGetProperty(propertyName, out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                string? s = el.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    list.Add(s);
                }
            }
        }
        return list;
    }
}
