using System.Globalization;
using Nexcore.Core.Math;

namespace Nexcore.Benchmark;

public sealed record CaptureValidationResult(
    bool IsValid,
    bool IsInconclusive,
    string SchemaVersion,
    string? ApplicationName,
    string? SwapChainAddress,
    int TotalRows,
    int ValidFrameCount,
    int ExcludedRowCount,
    int DroppedOrLostRows,
    FrameSummary? Summary,
    string DiagnosisNote);

/// <summary>
/// Validated PresentMon CSV parser (v1/v2 schemas, AC16, AC31, docs/07_BENCHMARK.md).
/// Rejects mixed swapchains, missing required columns, ETW lost events, or invalid intervals without fabricating FPS.
/// </summary>
public static class PresentMonCsvParser
{
    public static CaptureValidationResult ParseCsv(string csvContent, double stutterThresholdMs = FrameStatistics.DefaultStutterThresholdMs)
    {
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            return Inconclusive("unknown", "Arquivo CSV vazio ou ausente.");
        }

        string[] lines = csvContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
        {
            return Inconclusive("unknown", "Captura sem amostras suficientes.");
        }

        string[] headers = lines[0].Split(',').Select(h => h.Trim()).ToArray();
        int idxFrameTime = FindColumn(headers, "FrameTime", "MsBetweenPresents", "msBetweenPresents");
        int idxApp = FindColumn(headers, "Application");
        int idxSwap = FindColumn(headers, "SwapChainAddress");
        int idxDropped = FindColumn(headers, "Dropped", "WasBatched");
        int idxLost = FindColumn(headers, "AllowsTearing", "EtwEventsLost");

        if (idxFrameTime < 0)
        {
            return Inconclusive("invalid_schema", "Schema CSV incompatível: coluna de intervalo (FrameTime / MsBetweenPresents) ausente.");
        }

        string schema = headers[idxFrameTime].Equals("FrameTime", StringComparison.OrdinalIgnoreCase)
            ? "PresentMon-v2"
            : "PresentMon-v1";

        var intervals = new List<double>();
        var swapChains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? appName = null;
        int excluded = 0;
        int droppedOrLost = 0;
        int totalRows = lines.Length - 1;

        for (int i = 1; i < lines.Length; i++)
        {
            string[] cols = lines[i].Split(',');
            if (cols.Length <= idxFrameTime)
            {
                excluded++;
                continue;
            }

            if (idxApp >= 0 && cols.Length > idxApp && appName is null)
            {
                appName = cols[idxApp].Trim();
            }

            if (idxSwap >= 0 && cols.Length > idxSwap)
            {
                string sc = cols[idxSwap].Trim();
                if (!string.IsNullOrEmpty(sc)) swapChains.Add(sc);
            }

            if (idxDropped >= 0 && cols.Length > idxDropped)
            {
                string d = cols[idxDropped].Trim();
                if (d == "1" || d.Equals("true", StringComparison.OrdinalIgnoreCase))
                {
                    droppedOrLost++;
                    excluded++;
                    continue;
                }
            }

            if (idxLost >= 0 && headers[idxLost].Equals("EtwEventsLost", StringComparison.OrdinalIgnoreCase) && cols.Length > idxLost)
            {
                if (int.TryParse(cols[idxLost].Trim(), out int lostCount) && lostCount > 0)
                {
                    return Inconclusive(schema, $"Perda de eventos ETW detectada ({lostCount} eventos perdidos); captura marcada como inconclusiva (AC31).");
                }
            }

            if (double.TryParse(cols[idxFrameTime].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double ms)
                && double.IsFinite(ms) && ms > 0 && ms < 60_000)
            {
                intervals.Add(ms);
            }
            else
            {
                excluded++;
            }
        }

        if (swapChains.Count > 1)
        {
            return Inconclusive(schema, $"Múltiplas swapchains misturadas ({swapChains.Count}); selecione uma única sessão/swapchain (AC31).");
        }

        if (intervals.Count == 0)
        {
            return Inconclusive(schema, "Nenhum intervalo de frame válido após filtragem.");
        }

        double lostRatio = totalRows > 0 ? droppedOrLost / (double)totalRows : 0;
        if (lostRatio > 0.05)
        {
            return Inconclusive(schema, $"Taxa excessiva de frames descartados ({lostRatio:P1}); captura inconclusiva.");
        }

        var summary = FrameStatistics.Calculate(intervals, stutterThresholdMs);
        string note = summary.IsLowConfidence
            ? $"Baixa confiança (n={summary.Count}, duração={summary.TotalDurationMs / 1000.0:F1}s; alvo >= 100 frames e >= 5s)."
            : $"Captura válida ({schema}, n={summary.Count}, duração={summary.TotalDurationMs / 1000.0:F1}s).";

        return new CaptureValidationResult(
            true,
            summary.IsLowConfidence,
            schema,
            appName,
            swapChains.FirstOrDefault(),
            totalRows,
            summary.Count,
            excluded,
            droppedOrLost,
            summary,
            note);
    }

    private static int FindColumn(string[] headers, params string[] candidates)
    {
        for (int i = 0; i < headers.Length; i++)
        {
            foreach (string c in candidates)
            {
                if (headers[i].Equals(c, StringComparison.OrdinalIgnoreCase)) return i;
            }
        }
        return -1;
    }

    private static CaptureValidationResult Inconclusive(string schema, string reason) =>
        new(false, true, schema, null, null, 0, 0, 0, 0, null, reason);
}
