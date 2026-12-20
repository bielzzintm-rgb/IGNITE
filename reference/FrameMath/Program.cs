using Nexcore.Reference;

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
    double[] mixedSample = [5.0, 15.0];
    double[] zeroSample = [0.0];
    double[] negSample = [-1.0];
    double[] nanSample = [double.NaN];
    double[] infSample = [double.PositiveInfinity];
    double[] maxSample = [double.MaxValue, double.MaxValue];
    var mixed = FrameStats.Calculate(mixedSample); Near(mixed.MeanFps, 100);
    if (mixed.OnePercentLow is not null) throw new InvalidOperationException("Low sample not flagged");
    Reject(Array.Empty<double>()); Reject(zeroSample); Reject(negSample); Reject(nanSample); Reject(infSample); Reject(maxSample);
    Console.WriteLine("PASS: C# deterministic frame-math fixtures"); return 0;
}
catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
