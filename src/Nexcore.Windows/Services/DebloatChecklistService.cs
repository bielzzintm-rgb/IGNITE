using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record OptionalFeatureOrTaskItem(
    string Id,
    string Name,
    string Kind,
    string Origin,
    bool IsProtected,
    string StateLabel,
    string RiskLabel);

public sealed record DebloatPlanPreview(
    string InventoryFingerprint,
    string PlanHash,
    IReadOnlyList<DebloatCandidateItem> SelectedItems,
    int R1Count,
    int R2Count,
    int ManuallyExcludedCount,
    bool RequiresIndividualR2Confirmation,
    string Summary);

/// <summary>
/// Granular Debloat checklist and Optional Features/Scheduled Tasks read-only inventory
/// (F07, DB01, DB02, AC49, AC68, docs/23_DEBLOAT_GRANULAR.md, docs/30_DEBLOAT_CHECKLIST_APPS.md).
/// Default selection is always none; presets only prefilter; SelectAllEligible preserves manual exclusions;
/// plan hash invalidates automatically when inventory changes.
/// </summary>
public sealed class DebloatChecklistService
{
    public IReadOnlyList<DebloatCandidateItem> BuildChecklist(
        IReadOnlyList<InstalledAppInfo> apps,
        IReadOnlyList<StartupEntryInfo> startupItems,
        IReadOnlyList<WindowsServiceInfo> services,
        TempScanSummary storageScan,
        IReadOnlyList<OptionalFeatureOrTaskItem> featuresAndTasks,
        string presetFilter = "Personalizado",
        IReadOnlyList<UserPrivacyToggleState>? userPrivacyStates = null)
    {
        var items = new List<DebloatCandidateItem>();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        void TryAdd(DebloatCandidateItem item)
        {
            if (seenIds.Add(item.Id)) items.Add(item);
        }

        // Group 1: Apps opcionais (Copilot, Clipchamp, Bing, Solitaire, etc. — remoção oficial no usuário)
        foreach (var app in apps.Where(a =>
            a.RemovalState == AppRemovalState.Protected
            || AppInventoryService.IsSafeRecommendedBloatApp(a)
            || a.CategoryTag.Contains("Opcional", StringComparison.OrdinalIgnoreCase)
            || a.DisplayName.Contains("Xbox", StringComparison.OrdinalIgnoreCase)
            || a.DisplayName.Contains("OneDrive", StringComparison.OrdinalIgnoreCase)).Take(35))
        {
            bool prot = app.RemovalState == AppRemovalState.Protected;
            bool eligible = !prot && app.RemovalState == AppRemovalState.Removable;
            TryAdd(new DebloatCandidateItem(
                $"app:{app.IdentityKey}",
                app.DisplayName,
                "Apps opcionais",
                app.Scope,
                RiskLevel.R2,
                eligible,
                prot,
                ScopeMatches: true,
                app.SourceType,
                prot ? "Protegido (essencial)" : (eligible ? "Removível (reinstalável na Loja)" : app.RemovalStateLabel)));
        }

        // Group 2: Recursos/capacidades & Group 4: Tarefas agendadas (DB01)
        foreach (var ft in featuresAndTasks.Take(25))
        {
            bool isTask = ft.Kind.Contains("Tarefa", StringComparison.OrdinalIgnoreCase);
            TryAdd(new DebloatCandidateItem(
                ft.Id,
                ft.Name,
                isTask ? "Tarefas agendadas" : "Recursos/capacidades",
                ft.Origin,
                RiskLevel.R1,
                Eligible: !ft.IsProtected,
                Protected: ft.IsProtected,
                ScopeMatches: true,
                ft.Kind,
                ft.IsProtected ? "Protegido (Microsoft/Sistema)" : ft.StateLabel));
        }

        // Group 3: Inicialização (R1)
        foreach (var st in startupItems.Take(20))
        {
            bool prot = st.IsProtected;
            TryAdd(new DebloatCandidateItem(
                $"startup:{st.Scope}:{st.Name}",
                st.Name,
                "Inicialização",
                st.Scope,
                RiskLevel.R1,
                Eligible: !prot,
                Protected: prot,
                ScopeMatches: true,
                st.SourceLocation,
                prot ? "Protegido (sistema/segurança)" : "Elegível (R1 reversível)"));
        }

        // Group 5: Serviços opcionais de terceiros (R1)
        foreach (var svc in services.Take(20))
        {
            bool prot = svc.IsProtected;
            TryAdd(new DebloatCandidateItem(
                $"service:{svc.ServiceName}",
                $"{svc.DisplayName} ({svc.ServiceName})",
                "Serviços",
                svc.StartType,
                RiskLevel.R1,
                Eligible: !prot,
                Protected: prot,
                ScopeMatches: true,
                "SCM",
                prot ? "Protegido (Windows/Segurança)" : "Elegível para revisão (terceiro)"));
        }

        // Group 6: Privacidade, anúncios, Bing e telemetria opcional (HKCU — 100% reversível com CAS)
        var privacyToggles = userPrivacyStates ?? new PrivacyAndRegistryService().InspectUserPrivacyToggles();
        foreach (var pt in privacyToggles)
        {
            TryAdd(new DebloatCandidateItem(
                $"privacy.hkcu:{pt.Spec.Id}",
                pt.Spec.SimpleLabel,
                pt.Spec.Category,
                "Preferência do usuário",
                RiskLevel.R1,
                Eligible: !pt.IsAlreadyOptimized,
                Protected: false,
                ScopeMatches: true,
                "HKCU",
                pt.IsAlreadyOptimized ? "Já otimizado" : "Disponível (100% reversível)"));
        }

        // Group 7: Armazenamento (temporários elegíveis)
        if (storageScan.EligibleCount > 0)
        {
            TryAdd(new DebloatCandidateItem(
                "storage:temp.eligible",
                $"Arquivos temporários inúteis ({storageScan.EligibleCount} arquivos • {storageScan.TotalEligibleBytes / (1024.0 * 1024.0):F1} MB)",
                "Limpeza de disco",
                "Temporários seguros",
                RiskLevel.R2,
                Eligible: true,
                Protected: false,
                ScopeMatches: true,
                "StorageCleanupService",
                "Pronto para limpar (confirmação)"));
        }

        // Presets ONLY prefilter visible scope; never authorize protected items or execute
        IEnumerable<DebloatCandidateItem> filtered = presetFilter switch
        {
            "Diagnóstico" => items.Where(i => i.Risk == RiskLevel.R0 || i.Protected),
            "Gaming" => items.Where(i => i.GroupName is "Inicialização" or "Tarefas agendadas" or "Serviços" or "Limpeza de disco" or "Privacidade e telemetria" or "Anúncios e sugestões" or "Apps opcionais" || i.Protected),
            _ => items
        };

        // Display actionable eligible items first, followed by clearly marked Protected items
        return filtered
            .OrderBy(i => i.Protected)
            .ThenByDescending(i => i.Eligible)
            .ThenBy(i => i.GroupName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Fast, read-only registry inspection of third-party vs Microsoft scheduled tasks and Windows optional features (DB01).
    /// </summary>
    public IReadOnlyList<OptionalFeatureOrTaskItem> InspectFeaturesAndTasksReadOnly()
    {
        var list = new List<OptionalFeatureOrTaskItem>();

        // 1. Scheduled tasks from TaskCache\Tree (read-only)
        try
        {
            using var tree = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\TaskCache\Tree", writable: false);
            if (tree is not null)
            {
                foreach (string topName in tree.GetSubKeyNames().Take(40))
                {
                    bool isMicrosoft = topName.Equals("Microsoft", StringComparison.OrdinalIgnoreCase)
                        || topName.Contains("Windows", StringComparison.OrdinalIgnoreCase)
                        || topName.Contains("Defender", StringComparison.OrdinalIgnoreCase)
                        || SafetyPolicy.IsProtectedService(topName);

                    list.Add(new OptionalFeatureOrTaskItem(
                        $"task:{topName}",
                        isMicrosoft ? $"Tarefas do sistema ({topName})" : $"Tarefa agendada: {topName}",
                        "Tarefa agendada",
                        isMicrosoft ? "Microsoft" : "Terceiro",
                        isMicrosoft,
                        isMicrosoft ? "Protegido" : "Revisar R1",
                        isMicrosoft ? "Protegido" : "R1"));
                }
            }
        }
        catch { /* fail closed to empty */ }

        // 2. Key optional Windows capabilities / features (fail-closed: unknown capabilities stay Protected per debloat_categories.json)
        try
        {
            using var capKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\CapabilityIndex", writable: false);
            if (capKey is not null)
            {
                foreach (string cap in capKey.GetSubKeyNames().Take(15))
                {
                    // Fail-closed (protected_or_unknown_never_eligible): Windows capabilities require DISM dependency verification before eligibility
                    list.Add(new OptionalFeatureOrTaskItem(
                        $"feature:{cap}",
                        cap,
                        "Recurso/capacidade",
                        "DISM / Windows",
                        IsProtected: true,
                        "Protegido (requer verificação DISM)",
                        "Protegido"));
                }
            }
        }
        catch { /* fail closed */ }

        if (list.Count == 0)
        {
            list.Add(new OptionalFeatureOrTaskItem(
                "task:windows-defender",
                "Windows Defender / Servicing",
                "Tarefa agendada",
                "Microsoft",
                true,
                "Protegido",
                "Protegido"));
        }

        return list.OrderBy(i => i.IsProtected).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string ComputeInventoryFingerprint(IEnumerable<DebloatCandidateItem> items)
    {
        string canonical = string.Join("\n", items
            .OrderBy(i => i.Id, StringComparer.Ordinal)
            .Select(i => $"{i.Id}|{i.Eligible}|{i.Protected}|{i.Risk}"));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    public static DebloatPlanPreview BuildPlanPreview(
        IReadOnlyList<DebloatCandidateItem> allItems,
        IReadOnlySet<string> selectedIds,
        IReadOnlySet<string> manualExclusions)
    {
        string fingerprint = ComputeInventoryFingerprint(allItems);
        var eligibleSet = new HashSet<string>(IgnitePolicyContracts.SelectAllEligible(allItems, manualExclusions), StringComparer.Ordinal);

        var selected = allItems
            .Where(i => selectedIds.Contains(i.Id) && eligibleSet.Contains(i.Id))
            .OrderBy(i => i.Id, StringComparer.Ordinal)
            .ToList();

        string planPayload = $"{fingerprint}\n{string.Join(",", selected.Select(s => s.Id))}";
        string planHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(planPayload)));

        int r1 = selected.Count(s => s.Risk == RiskLevel.R1);
        int r2 = selected.Count(s => s.Risk == RiskLevel.R2);

        string summary = selected.Count == 0
            ? "Nenhum item elegível selecionado. Selecionar não executa nenhuma alteração."
            : $"{selected.Count} item(ns) no plano (R1: {r1}, R2: {r2}). Política debloat_categories.json em modo preview_only; itens R2 exigem confirmação individual.";

        return new DebloatPlanPreview(
            fingerprint,
            planHash,
            selected,
            r1,
            r2,
            manualExclusions.Count,
            RequiresIndividualR2Confirmation: r2 > 0,
            summary);
    }
}
