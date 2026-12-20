using System.Text.Json;

namespace Nexcore.Core.Catalog;

public sealed record ServiceHintEntry(
    string ServiceName,
    string SimpleLabel,
    string Purpose,
    string Classification, // candidate | context_only | protected
    string SourceId,
    string Condition);

/// <summary>
/// Loads IGNITE 6.0 plain-language translations (plain_language_60.json, AC225)
/// and the 30 Windows service classification hints (service_candidates_60.json, AC213–AC220).
/// Hints are strictly discovery metadata, never automatic approval lists.
/// </summary>
public sealed class PlainLanguageAndHintsCatalog
{
    private const long MaxCatalogBytes = 2 * 1024 * 1024;

    private readonly Dictionary<string, string> _terms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ServiceHintEntry> _serviceHints = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> PlainTerms => _terms;
    public IReadOnlyDictionary<string, ServiceHintEntry> ServiceHints => _serviceHints;

    public PlainLanguageAndHintsCatalog()
    {
        SeedDefaultTerms();
    }

    public static PlainLanguageAndHintsCatalog LoadFromCatalogOrFallback(string? baseDirectory = null)
    {
        var cat = new PlainLanguageAndHintsCatalog();
        string? catalogDir = ResolveCatalogDirectory(baseDirectory);
        if (catalogDir is null) return cat;

        TryLoadPlainTerms(Path.Combine(catalogDir, "plain_language_60.json"), cat);
        TryLoadServiceHints(Path.Combine(catalogDir, "service_candidates_60.json"), cat);
        return cat;
    }

    public string FormatRiskLabel(string riskCode) => riskCode.Trim().ToUpperInvariant() switch
    {
        "R0" => "Só consulta",
        "R1" => "Alteração reversível",
        "R2" => "Atenção: mudança importante",
        _ => riskCode
    };

    public string GetPlainTerm(string key, string fallback) =>
        _terms.TryGetValue(key, out string? v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

    public ServiceHintEntry? GetServiceHint(string serviceName) =>
        !string.IsNullOrWhiteSpace(serviceName) && _serviceHints.TryGetValue(serviceName.Trim(), out var h) ? h : null;

    private void SeedDefaultTerms()
    {
        _terms["snapshot"] = "Cópia das configurações anteriores";
        _terms["SHA-256"] = "Verificação da integridade";
        _terms["CAS"] = "Restaurar alterações sem apagar outras mudanças";
        _terms["R0"] = "Só consulta";
        _terms["R1"] = "Alteração reversível";
        _terms["R2"] = "Atenção: mudança importante";
        _terms["CA"] = "Na tomada";
        _terms["DC"] = "Na bateria";
        _terms["GUID"] = "Identificação do plano";
        _terms["CPMinCores"] = "Núcleos disponíveis";
        _terms["EPP"] = "Preferência de energia";
        _terms["PERFBOOSTMODE"] = "Modo turbo";
        _terms["readback"] = "Confirmando alterações";
        _terms["WUA"] = "Windows Update";
        _terms["INF/CAT"] = "Pacote e assinatura do driver";
        _terms["SvcHostSplitThresholdInKB"] = "Agrupamento de serviços (avançado)";
    }

    private static void TryLoadPlainTerms(string path, PlainLanguageAndHintsCatalog cat)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > MaxCatalogBytes) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("examples", out var ex) && ex.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in ex.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                        cat._terms[prop.Name] = prop.Value.GetString()!;
                }
            }
        }
        catch { /* fallback seeded */ }
    }

    private static void TryLoadServiceHints(string path, PlainLanguageAndHintsCatalog cat)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > MaxCatalogBytes) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("entries", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    string hint = el.TryGetProperty("service_hint", out var h) ? h.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(hint)) continue;
                    string label = el.TryGetProperty("label", out var l) ? l.GetString() ?? hint : hint;
                    string purpose = el.TryGetProperty("purpose", out var p) ? p.GetString() ?? "" : "";
                    string cls = el.TryGetProperty("classification", out var c) ? c.GetString() ?? "context_only" : "context_only";
                    string src = el.TryGetProperty("source", out var s) ? s.GetString() ?? "S225" : "S225";
                    string cond = el.TryGetProperty("condition", out var cd) ? cd.GetString() ?? "" : "";
                    cat._serviceHints[hint] = new ServiceHintEntry(hint, label, purpose, cls, src, cond);
                }
            }
        }
        catch { /* non-fatal */ }
    }

    private static string? ResolveCatalogDirectory(string? baseDirectory)
    {
        string start = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        var dir = new DirectoryInfo(Path.GetFullPath(start));
        for (int i = 0; i < 6 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir.FullName, "catalog");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "service_candidates_60.json")))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }
}
