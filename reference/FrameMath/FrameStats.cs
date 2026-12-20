namespace Nexcore.Reference;

public sealed record Summary(int Count, double MeanFps, double P95Ms, double P99Ms, double? OnePercentLow);

public static class FrameStats
{
    // Caller validates capture schema and selects a single session/swapchain.
    public static Summary Calculate(IReadOnlyList<double> intervalsMs)
    {
        ArgumentNullException.ThrowIfNull(intervalsMs);
        if (intervalsMs.Count is < 1 or > 10_000_000)
            throw new ArgumentOutOfRangeException(nameof(intervalsMs));
        var sorted = intervalsMs.ToArray();
        if (sorted.Any(x => !double.IsFinite(x) || x <= 0))
            throw new ArgumentException("Invalid frame interval", nameof(intervalsMs));
        Array.Sort(sorted);
        double total = sorted.Sum();
        double fps = 1000.0 * sorted.Length / total;
        if (!double.IsFinite(total) || !double.IsFinite(fps) || fps <= 0)
            throw new ArgumentException("Invalid aggregate", nameof(intervalsMs));
        int count = sorted.Length;
        double? low = null;
        if (count >= 100)
        {
            int tail = (int)Math.Ceiling(count * 0.01);
            double value = 1000.0 / sorted.Skip(count - tail).Average();
            if (!double.IsFinite(value) || value <= 0)
                throw new ArgumentException("Invalid tail aggregate", nameof(intervalsMs));
            low = value;
        }
        return new Summary(count, fps, Rank(sorted, 0.95), Rank(sorted, 0.99), low);
    }
    private static double Rank(double[] sorted, double p) => sorted[(int)Math.Ceiling(p * sorted.Length) - 1];
}
