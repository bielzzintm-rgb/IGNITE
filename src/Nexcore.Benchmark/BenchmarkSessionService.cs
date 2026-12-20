using System.Globalization;
using System.Text;
using Nexcore.Core.Math;

namespace Nexcore.Benchmark;

public enum BenchmarkCondition
{
    ConditionAGameOnly,
    ConditionBGamePlusSecondaryLoad,
    ConditionCGamePlusLoadPlusNexcorePassive,
    ConditionDGamePlusLoadPlusApprovedAction
}

public sealed record BenchmarkRunRecord(
    string RunId,
    BenchmarkCondition Condition,
    string ScenarioName,
    string HardwareTag,
    FrameSummary Stats,
    double? SecondaryDroppedFramesPercent,
    DateTimeOffset RecordedUtc);

public sealed record PairedComparisonReport(
    double? OverheadDeltaPercentCvsB,
    double? ActionEffectDeltaPercentDvsC,
    double? WorkloadCostDeltaPercentBvsA,
    bool SecondaryQualityPreserved,
    string Conclusion,
    string MethodologyNote);

/// <summary>
/// Structured A/B/C/D benchmark protocol engine (docs/07_BENCHMARK.md, docs/15_WORKLOAD.md, AC16, AC32).
/// Never fabricates FPS or extrapolates across machines.
/// </summary>
public sealed class BenchmarkSessionService
{
    private readonly List<BenchmarkRunRecord> _runs = [];

    public IReadOnlyList<BenchmarkRunRecord> Runs => _runs;

    public void AddRun(BenchmarkRunRecord run)
    {
        ArgumentNullException.ThrowIfNull(run);
        _runs.Add(run);
    }

    public PairedComparisonReport EvaluatePairedProtocol()
    {
        var medA = MedianFps(BenchmarkCondition.ConditionAGameOnly);
        var medB = MedianFps(BenchmarkCondition.ConditionBGamePlusSecondaryLoad);
        var medC = MedianFps(BenchmarkCondition.ConditionCGamePlusLoadPlusNexcorePassive);
        var medD = MedianFps(BenchmarkCondition.ConditionDGamePlusLoadPlusApprovedAction);

        double? bVsA = medA.HasValue && medB.HasValue ? Math.Round(FrameStatistics.PairedDeltaPercent(medA.Value, medB.Value), 2) : null;
        double? cVsB = medB.HasValue && medC.HasValue ? Math.Round(FrameStatistics.PairedDeltaPercent(medB.Value, medC.Value), 2) : null;
        double? dVsC = medC.HasValue && medD.HasValue ? Math.Round(FrameStatistics.PairedDeltaPercent(medC.Value, medD.Value), 2) : null;

        bool secondaryOk = _runs
            .Where(r => r.SecondaryDroppedFramesPercent.HasValue)
            .All(r => r.SecondaryDroppedFramesPercent!.Value <= 1.0);

        string conclusion;
        if (!medA.HasValue && !medB.HasValue && !medC.HasValue && !medD.HasValue)
        {
            conclusion = "Inconclusivo — nenhuma captura real importada/executada.";
        }
        else if (!secondaryOk)
        {
            conclusion = "Rejeitado — perda de qualidade > 1% na carga secundária (gravação local).";
        }
        else if (cVsB.HasValue && cVsB.Value < -1.5)
        {
            conclusion = $"Alerta de overhead — NEXCORE passivo apresentou delta de {cVsB.Value:+0.00;-0.00}% (C vs B).";
        }
        else if (dVsC.HasValue && Math.Abs(dVsC.Value) < 1.5)
        {
            conclusion = $"Inconclusivo — diferença D vs C ({dVsC.Value:+0.00;-0.00}%) dentro da margem de variabilidade.";
        }
        else if (dVsC.HasValue)
        {
            conclusion = $"Delta pareado D vs C: {dVsC.Value:+0.00;-0.00}% (somente para esta máquina e cena; sem extrapolação).";
        }
        else
        {
            conclusion = "Parcial — complete condições A/B/C/D na mesma cena (mínimo 5 repetições) para análise pareada.";
        }

        return new PairedComparisonReport(
            cVsB,
            dVsC,
            bVsA,
            secondaryOk,
            conclusion,
            "Metodologia docs/07_BENCHMARK.md: FPS médio = 1000*n/soma(ms); p95/p99 nearest-rank; 1% low = 1000/média(ceil(0.01*n) mais lentos).");
    }

    public string ExportCsv(string destinationPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("run_id,condition,scenario,hardware_tag,frames,mean_fps,p95_ms,p99_ms,one_percent_low,stutters_per_min,secondary_drop_pct,recorded_utc");
        foreach (var r in _runs)
        {
            sb.AppendLine(string.Join(",",
                r.RunId,
                r.Condition,
                EscapeCsv(r.ScenarioName),
                EscapeCsv(r.HardwareTag),
                r.Stats.Count,
                r.Stats.MeanFps.ToString("F2", CultureInfo.InvariantCulture),
                r.Stats.P95Ms.ToString("F2", CultureInfo.InvariantCulture),
                r.Stats.P99Ms.ToString("F2", CultureInfo.InvariantCulture),
                r.Stats.OnePercentLow?.ToString("F2", CultureInfo.InvariantCulture) ?? "N/D",
                r.Stats.StuttersPerMinute.ToString("F2", CultureInfo.InvariantCulture),
                r.SecondaryDroppedFramesPercent?.ToString("F2", CultureInfo.InvariantCulture) ?? "N/D",
                r.RecordedUtc.ToString("O")));
        }

        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(destinationPath, sb.ToString(), Encoding.UTF8);
        return destinationPath;
    }

    private double? MedianFps(BenchmarkCondition cond)
    {
        var vals = _runs.Where(r => r.Condition == cond).Select(r => r.Stats.MeanFps).ToList();
        return vals.Count > 0 ? FrameStatistics.Median(vals) : null;
    }

    private static string EscapeCsv(string s) => $"\"{s.Replace("\"", "\"\"")}\"";
}
