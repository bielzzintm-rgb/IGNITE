namespace Nexcore.Core.Math;

public sealed record FrameSummary(
    int Count,
    double MeanFps,
    double P95Ms,
    double P99Ms,
    double? OnePercentLow,
    double? ZeroPointOnePercentLow,
    int StutterCount,
    double StuttersPerMinute,
    double TotalDurationMs,
    bool IsLowConfidence);

public static class FrameStatistics
{
    public const int MaxSamples = 10_000_000;
    public const double DefaultStutterThresholdMs = 50.0;

    /// <summary>
    /// Deterministic frame statistics matching reference/FrameMath/FrameStats.cs and docs/07_BENCHMARK.md.
    /// Caller must validate capture schema and ensure single session/swapchain.
    /// </summary>
    public static FrameSummary Calculate(
        IReadOnlyList<double> intervalsMs,
        double stutterThresholdMs = DefaultStutterThresholdMs)
    {
        ArgumentNullException.ThrowIfNull(intervalsMs);
        if (intervalsMs.Count is < 1 or > MaxSamples)
        {
            throw new ArgumentOutOfRangeException(nameof(intervalsMs), "Sample count must be between 1 and 10,000,000.");
        }

        if (!double.IsFinite(stutterThresholdMs) || stutterThresholdMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(stutterThresholdMs), "Stutter threshold must be positive and finite.");
        }

        var sorted = new double[intervalsMs.Count];
        double total = 0;
        int stutters = 0;
        for (int i = 0; i < intervalsMs.Count; i++)
        {
            double value = intervalsMs[i];
            if (!double.IsFinite(value) || value <= 0)
            {
                throw new ArgumentException($"Invalid frame interval at index {i}: {value}.", nameof(intervalsMs));
            }

            sorted[i] = value;
            total += value;
            if (value > stutterThresholdMs)
            {
                stutters++;
            }
        }

        if (!double.IsFinite(total) || total <= 0)
        {
            throw new ArgumentException("Invalid aggregate frame duration.", nameof(intervalsMs));
        }

        Array.Sort(sorted);
        int count = sorted.Length;
        double meanFps = 1000.0 * count / total;
        if (!double.IsFinite(meanFps) || meanFps <= 0)
        {
            throw new ArgumentException("Invalid aggregate FPS.", nameof(intervalsMs));
        }

        double? onePercentLow = null;
        if (count >= 100)
        {
            int tail = (int)System.Math.Ceiling(count * 0.01);
            double tailAvg = TailAverage(sorted, tail);
            double value = 1000.0 / tailAvg;
            if (!double.IsFinite(value) || value <= 0)
            {
                throw new ArgumentException("Invalid 1% low aggregate.", nameof(intervalsMs));
            }
            onePercentLow = value;
        }

        double? zeroPointOnePercentLow = null;
        if (count >= 1000)
        {
            int tail01 = (int)System.Math.Ceiling(count * 0.001);
            double tailAvg01 = TailAverage(sorted, tail01);
            double value01 = 1000.0 / tailAvg01;
            if (!double.IsFinite(value01) || value01 <= 0)
            {
                throw new ArgumentException("Invalid 0.1% low aggregate.", nameof(intervalsMs));
            }
            zeroPointOnePercentLow = value01;
        }

        double minutes = total / 60_000.0;
        double stuttersPerMin = minutes > 0 ? stutters / minutes : 0;

        return new FrameSummary(
            Count: count,
            MeanFps: meanFps,
            P95Ms: NearestRank(sorted, 0.95),
            P99Ms: NearestRank(sorted, 0.99),
            OnePercentLow: onePercentLow,
            ZeroPointOnePercentLow: zeroPointOnePercentLow,
            StutterCount: stutters,
            StuttersPerMinute: stuttersPerMin,
            TotalDurationMs: total,
            IsLowConfidence: count < 100 || total < 5_000.0);
    }

    public static double PairedDeltaPercent(double baselineFps, double candidateFps)
    {
        if (!double.IsFinite(baselineFps) || !double.IsFinite(candidateFps) || baselineFps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(baselineFps), "Baseline FPS must be positive and finite.");
        }

        return (candidateFps - baselineFps) / baselineFps * 100.0;
    }

    public static double Median(IReadOnlyList<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            throw new ArgumentException("Values cannot be empty.", nameof(values));
        }

        var copy = values.ToArray();
        if (copy.Any(v => !double.IsFinite(v)))
        {
            throw new ArgumentException("Values must be finite.", nameof(values));
        }

        Array.Sort(copy);
        int mid = copy.Length / 2;
        return copy.Length % 2 == 1 ? copy[mid] : (copy[mid - 1] + copy[mid]) / 2.0;
    }

    private static double NearestRank(double[] sorted, double percentile)
    {
        int index = (int)System.Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[System.Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static double TailAverage(double[] sorted, int tailCount)
    {
        double sum = 0;
        int start = sorted.Length - tailCount;
        for (int i = start; i < sorted.Length; i++)
        {
            sum += sorted[i];
        }
        return sum / tailCount;
    }
}
