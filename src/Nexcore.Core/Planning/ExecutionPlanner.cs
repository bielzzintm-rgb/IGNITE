using System.Security.Cryptography;
using System.Text;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Core.Planning;

public sealed record PlanBuildOutcome(
    bool Succeeded,
    ExecutionPlan? Plan,
    IReadOnlyList<string> Errors);

public sealed class ExecutionPlanner
{
    public static readonly TimeSpan DefaultPlanLifetime = TimeSpan.FromMinutes(10);

    public PlanBuildOutcome BuildPlan(
        IReadOnlyList<PlannedAction> candidates,
        DateTimeOffset? nowUtc = null,
        TimeSpan? lifetime = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var errors = new List<string>();
        var warnings = new List<string>();

        if (candidates.Count == 0)
        {
            errors.Add("Nenhuma ação selecionada para o plano.");
            return new PlanBuildOutcome(false, null, errors);
        }

        var byId = new Dictionary<string, PlannedAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in candidates)
        {
            if (SafetyPolicy.IsActionProhibited(item.Definition))
            {
                errors.Add($"Ação proibida pela política de segurança: {item.Definition.Id}");
                continue;
            }

            if (!item.Capability.IsSupported)
            {
                errors.Add($"Ação '{item.Definition.Id}' bloqueada por compatibilidade ({item.Capability.State}): {item.Capability.Reason}");
                continue;
            }

            if (!byId.TryAdd(item.Definition.Id, item))
            {
                errors.Add($"Ação duplicada no plano: {item.Definition.Id}");
            }
        }

        if (errors.Count > 0)
        {
            return new PlanBuildOutcome(false, null, errors);
        }

        // Conflict detection
        foreach (var item in candidates)
        {
            if (item.Definition.ConflictsWith is null) continue;
            foreach (string conflictId in item.Definition.ConflictsWith)
            {
                if (byId.ContainsKey(conflictId))
                {
                    errors.Add($"Conflito detectado entre '{item.Definition.Id}' e '{conflictId}'.");
                }
            }
        }

        if (errors.Count > 0)
        {
            return new PlanBuildOutcome(false, null, errors);
        }

        // Topological sort with cycle detection
        var ordered = new List<PlannedAction>(candidates.Count);
        var visitState = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); // 0=unvisited, 1=visiting, 2=visited

        bool Visit(string id)
        {
            if (visitState.TryGetValue(id, out int state))
            {
                if (state == 1)
                {
                    errors.Add($"Dependência cíclica detectada envolvendo '{id}'.");
                    return false;
                }
                if (state == 2) return true;
            }

            visitState[id] = 1;
            var node = byId[id];

            if (node.Definition.Dependencies is not null)
            {
                foreach (string depId in node.Definition.Dependencies)
                {
                    if (!byId.ContainsKey(depId))
                    {
                        errors.Add($"Dependência obrigatória ausente no plano: '{depId}' (requerida por '{id}').");
                        return false;
                    }

                    if (!Visit(depId)) return false;
                }
            }

            visitState[id] = 2;
            ordered.Add(node);
            return true;
        }

        foreach (var item in candidates)
        {
            if (!Visit(item.Definition.Id))
            {
                return new PlanBuildOutcome(false, null, errors);
            }
        }

        foreach (var action in ordered)
        {
            if (!action.IsReversible || action.Definition.Risk == RiskLevel.R2)
            {
                warnings.Add($"Ação '{action.Definition.Id}' (R2) não possui reversão automática garantida; requer confirmação explícita.");
            }
        }

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var expires = timestamp + (lifetime ?? DefaultPlanLifetime);
        string hash = ComputePlanHash(ordered);

        var plan = new ExecutionPlan(
            Guid.NewGuid(),
            hash,
            timestamp,
            expires,
            ordered,
            warnings);

        return new PlanBuildOutcome(true, plan, errors);
    }

    public static string ComputePlanHash(IReadOnlyList<PlannedAction> orderedActions)
    {
        var sb = new StringBuilder();
        foreach (var a in orderedActions)
        {
            sb.Append(a.Definition.Id).Append('|')
              .Append(a.Scope).Append('|')
              .Append(a.CurrentStateSummary).Append('|')
              .Append(a.DesiredStateSummary).Append('|')
              .Append(a.Definition.Risk).Append('\n');
        }

        byte[] bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes);
    }
}
