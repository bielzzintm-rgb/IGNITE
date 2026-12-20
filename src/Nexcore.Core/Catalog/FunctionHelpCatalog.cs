using System.Text.Json;
using Nexcore.Core.Contracts;

namespace Nexcore.Core.Catalog;

public sealed record FunctionHelpInfo(
    string Id,
    string Description,
    string Risk,
    string DoesNot,
    IReadOnlyList<string> Requirements,
    string State,
    string Rollback,
    IReadOnlyList<string> Sources,
    IReadOnlyList<string> AcceptanceCriteria)
{
    public string RequirementsSummary => Requirements.Count == 0 ? "Nenhum pré-requisito adicional" : string.Join(", ", Requirements);
    public string SourcesSummary => Sources.Count == 0 ? "Local" : string.Join(", ", Sources);
    public string RollbackDisplay => Rollback switch
    {
        "compare_and_swap" => "Reversão Compare-and-Swap (restaura somente se o estado atual coincidir com o aplicado pelo IGNITE)",
        "none" => "Somente leitura ou ação sem reversão automática",
        "manual" => "Recuperação manual orientada",
        "irreversible" => "Irreversível (exige confirmação explícita R2)",
        _ => Rollback
    };
}

/// <summary>
/// Loads PT-BR contextual help descriptions from catalog/function_help.json (AC208, docs/14_DESIGN_DESCRICOES.md).
/// Filters out retired actions from executable help lists while keeping honest metadata.
/// </summary>
public sealed class FunctionHelpCatalog
{
    private readonly Dictionary<string, string> _areas = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FunctionHelpInfo> _actions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Areas => _areas;
    public IReadOnlyDictionary<string, FunctionHelpInfo> Actions => _actions;

    public FunctionHelpCatalog()
    {
        SeedFallbackAreas();
    }

    public static FunctionHelpCatalog LoadFromCatalogOrFallback(string? baseDirectory = null)
    {
        var catalog = new FunctionHelpCatalog();
        string? jsonPath = ResolveHelpJsonPath(baseDirectory);
        if (jsonPath is null)
            return catalog;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;

            if (root.TryGetProperty("areas", out var areasEl) && areasEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in areasEl.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        catalog._areas[prop.Name] = prop.Value.GetString() ?? "";
                }
            }

            if (root.TryGetProperty("actions", out var actionsEl) && actionsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in actionsEl.EnumerateObject())
                {
                    var el = prop.Value;
                    string desc = GetString(el, "description");
                    string risk = GetString(el, "risk", "R0");
                    string doesNot = GetString(el, "does_not");
                    string state = GetString(el, "state", "not_verified");
                    string rollback = GetString(el, "rollback", "none");
                    var reqs = GetStringArray(el, "requirements");
                    var sources = GetStringArray(el, "sources");
                    var acs = GetStringArray(el, "acceptance");

                    catalog._actions[prop.Name] = new FunctionHelpInfo(
                        prop.Name, desc, risk, doesNot, reqs, state, rollback, sources, acs);
                }
            }
        }
        catch
        {
            // Keep seeded fallback areas on parse error without crashing startup
        }

        return catalog;
    }

    public string GetAreaDescription(string areaTitle)
    {
        if (!string.IsNullOrWhiteSpace(areaTitle) && _areas.TryGetValue(areaTitle, out var desc))
            return desc;
        return "Área funcional do IGNITE com verificações de compatibilidade e consentimento explícito.";
    }

    public FunctionHelpInfo? GetActionHelp(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return null;
        return _actions.TryGetValue(actionId, out var info) ? info : null;
    }

    public IReadOnlyList<FunctionHelpInfo> GetActiveExecutableHelp()
    {
        return _actions.Values
            .Where(a => !Ignite55Contracts.IsRetiredAction(a.Id))
            .OrderBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private void SeedFallbackAreas()
    {
        _areas["Início"] = "Saúde e indicadores sincronizados em tempo real; ciclo seguro com prévia.";
        _areas["CPU"] = "Topologia, estacionamento, energia e boost nativo por política do Windows.";
        _areas["Desempenho"] = "Monitoração sincronizada, GPU, memória, processos e diagnóstico de métricas.";
        _areas["Gaming"] = "Biblioteca de jogos com perfis individuais, FPS/HUD, benchmark e jogo + live.";
        _areas["Rede"] = "IGNITE DNS por adaptador (IPv4/IPv6) e testes de conectividade sem promessas artificiais.";
        _areas["Debloat"] = "Preset conservador de serviços opcionais do Windows e checklist granular com reversão.";
        _areas["Aplicativos"] = "Inventário e desinstalação oficial suportada preservando WebView2.";
        _areas["Drivers"] = "Inventário PnP local, catálogo assinado independente, importação local INF/CAT e WUA opcional.";
        _areas["Sistema"] = "Preferências suportadas, registro allowlisted e diagnóstico de compatibilidade.";
        _areas["Saúde do PC"] = "ClamAV independente, Defender opcional, cofre AES-GCM/DPAPI, SFC/DISM, SSD e pós-infecção.";
        _areas["Recuperação"] = "Action Ledger SHA-256, snapshots, restauração Compare-and-Swap e histórico.";
        _areas["Configurações"] = "Quatro temas, ícones Lucide locais, segundo plano/bandeja e atualização assinada.";
    }

    private static string? ResolveHelpJsonPath(string? baseDirectory)
    {
        const long maxHelpJsonBytes = 2 * 1024 * 1024; // 2 MiB hard cap (P2-4)
        string start = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        string localCandidate = Path.Combine(start, "catalog", "function_help.json");
        if (File.Exists(localCandidate) && new FileInfo(localCandidate).Length <= maxHelpJsonBytes)
            return localCandidate;

        // Only walk up inside a verified development repository containing Nexcore.sln (never C:\catalog\)
        var dir = new DirectoryInfo(start);
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Nexcore.sln")))
            {
                string repoCandidate = Path.Combine(dir.FullName, "catalog", "function_help.json");
                if (File.Exists(repoCandidate) && new FileInfo(repoCandidate).Length <= maxHelpJsonBytes)
                    return repoCandidate;
                break;
            }
            dir = dir.Parent;
        }
        return null;
    }

    private static string GetString(JsonElement el, string prop, string fallback = "") =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? fallback) : fallback;

    private static IReadOnlyList<string> GetStringArray(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                list.Add(item.GetString() ?? "");
        }
        return list;
    }
}
