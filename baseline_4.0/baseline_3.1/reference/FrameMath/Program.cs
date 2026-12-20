using Ignite.Reference;

static void Near(double actual, double expected)
{
    if (!double.IsFinite(actual) || Math.Abs(actual - expected) > 1e-8 * Math.Max(1, Math.Abs(expected)))
        throw new InvalidOperationException($"Expected {expected}, got {actual}");
}
static void Reject(double[] values)
{
    try { FrameStats.Calculate(values); }
    catch (ArgumentException) { return; }
    throw new InvalidOperationException("Invalid input accepted");
}
try
{
    var constant = FrameStats.Calculate(Enumerable.Repeat(10.0, 100).ToArray());
    Near(constant.MeanFps, 100); Near(constant.P99Ms, 10); Near(constant.OnePercentLow ?? -1, 100);
    var spike = FrameStats.Calculate(Enumerable.Repeat(10.0, 99).Append(100.0).ToArray());
    Near(spike.MeanFps, 100000.0 / 1090); Near(spike.P99Ms, 10); Near(spike.OnePercentLow ?? -1, 10);
    var mixed = FrameStats.Calculate(new[] { 5.0, 15.0 }); Near(mixed.MeanFps, 100);
    if (mixed.OnePercentLow is not null) throw new InvalidOperationException("Low sample not flagged");
    Reject(Array.Empty<double>()); Reject(new[] {0.0}); Reject(new[] {-1.0}); Reject(new[] {double.NaN}); Reject(new[] {double.PositiveInfinity}); Reject(new[] {double.MaxValue, double.MaxValue});
    Console.WriteLine("PASS: C# deterministic frame-math fixtures"); return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
