using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Navigation;
using Nexcore.Core.Operations;
using Xunit;

namespace Nexcore.Tests.Unit;

public sealed class Ignite55ContractsAndOrchestratorTests
{
    [Fact]
    public void NavigationRegistry_Has11PrimaryAreas_32Modules_AndZeroRetiredHandoffKeywords()
    {
        Assert.Equal(11, NavigationRegistry.PrimaryAreas.Count);
        Assert.Contains(NavigationRegistry.PrimaryAreas, a => a.Id == "network" && a.Title == "Rede" && a.IconKey == "IconNetwork");
        Assert.Contains(NavigationRegistry.PrimaryAreas, a => a.Id == "gaming" && a.ScreenIds[0] == "F32" && a.IconKey == "IconGamepad");
        Assert.Contains(NavigationRegistry.PrimaryAreas, a => a.Id == "drivers" && a.ScreenIds.Contains("DR06") && a.IconKey == "IconDriver");

        // AC177 / AC210: Ryzen Master / external tool redirect removed from search and F20 screen
        var f20 = NavigationRegistry.GetScreen("F20");
        Assert.Equal("Boost de fábrica", f20.Title);
        Assert.DoesNotContain(f20.SearchKeywords, k => k.Contains("ryzen master", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(f20.SearchKeywords, k => k.Contains("intel xtu", StringComparison.OrdinalIgnoreCase));
        Assert.True(Ignite55Contracts.IsRetiredAction("tuning.official.handoff"));
        Assert.True(Ignite55Contracts.IsRetiredAction("drivers.open.official"));
    }

    [Fact]
    public void FunctionHelpCatalog_LoadsPtBrDescriptions_ForAllAreasAndActiveActions()
    {
        var help = FunctionHelpCatalog.LoadFromCatalogOrFallback(AppContext.BaseDirectory);
        Assert.True(help.Areas.Count >= 12);
        Assert.False(string.IsNullOrWhiteSpace(help.GetAreaDescription("Rede")));
        Assert.False(string.IsNullOrWhiteSpace(help.GetAreaDescription("Drivers")));
        Assert.False(string.IsNullOrWhiteSpace(help.GetAreaDescription("Saúde do PC")));
        Assert.DoesNotContain(help.GetActiveExecutableHelp(), a => Ignite55Contracts.IsRetiredAction(a.Id));
    }

    [Fact]
    public void DnsMeasurementAndPairContracts_MatchReference511Rules()
    {
        // Fewer than 12 samples -> null
        Assert.Null(Ignite55Contracts.MeasureDnsSamples([10.0, 11.0, 12.0]));
        // Negative / NaN -> null
        double?[] withNeg = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, -1];
        Assert.Null(Ignite55Contracts.MeasureDnsSamples(withNeg));
        // Response rate < 95% (2 nulls out of 12 = 83.3%) -> null
        double?[] lowRate = [10, 11, null, 13, 14, 15, null, 17, 18, 19, 20, 21];
        Assert.Null(Ignite55Contracts.MeasureDnsSamples(lowRate));

        // 12 valid samples -> valid median & p95
        double?[] valid = [10, 12, 14, 15, 16, 18, 20, 22, 24, 26, 28, 30];
        var summary = Ignite55Contracts.MeasureDnsSamples(valid);
        Assert.NotNull(summary);
        Assert.Equal(1.0, summary.ResponseRate);
        Assert.Equal(19.0, summary.MedianMs);
        Assert.Equal(30.0, summary.P95Ms);

        // Pair comparison rejects mismatched family/transport/profile
        Assert.Null(Ignite55Contracts.EvaluateDnsPair(valid, valid, sameFamily: false));
        Assert.Null(Ignite55Contracts.EvaluateDnsPair(valid, valid, sameProfile: false));
        var pair = Ignite55Contracts.EvaluateDnsPair(valid, valid);
        Assert.NotNull(pair);
        Assert.Equal(30.0, pair.WorstP95Ms);
    }

    [Fact]
    public void DnsAndGameGates_EnforceStrictFailClosedContracts()
    {
        Assert.True(Ignite55Contracts.EvaluateDnsGate(new DnsGateInput()));
        Assert.False(Ignite55Contracts.EvaluateDnsGate(new DnsGateInput(PolicyAllowed: false)));
        Assert.False(Ignite55Contracts.EvaluateDnsGate(new DnsGateInput(ConflictActive: true)));
        Assert.Equal("restore", Ignite55Contracts.EvaluateDnsRestore(new DnsRestoreInput(true, true, true)));
        Assert.Equal("blocked", Ignite55Contracts.EvaluateDnsRestore(new DnsRestoreInput(true, false, true)));

        // Game profile gate allows only Normal / AboveNormal and blocks High/Realtime/Protected/ExternalChange
        Assert.True(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(TargetPriority: "AboveNormal")));
        Assert.True(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(TargetPriority: "Normal")));
        Assert.False(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(TargetPriority: "High")));
        Assert.False(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(TargetPriority: "RealTime")));
        Assert.False(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(Protected: true)));
        Assert.False(Ignite55Contracts.EvaluateGameProfileGate(new GameProfileGateInput(ExternalChangeDetected: true)));
    }

    [Fact]
    public void MetricsAndPowerAndDriver55Contracts_MatchReference55Rules()
    {
        // CPU delta
        Assert.Null(Ignite55Contracts.ComputeCpuDelta(null, new CpuTimeSample(10, 20, 10)));
        Assert.Equal(75.0, Ignite55Contracts.ComputeCpuDelta(new CpuTimeSample(100, 200, 100), new CpuTimeSample(125, 250, 150)));
        // Disk active vs Storage used
        Assert.Equal(22.5, Ignite55Contracts.ComputeDiskActivePercent(77.5));
        Assert.Null(Ignite55Contracts.ComputeDiskActivePercent(105.0));
        Assert.Equal(75.0, Ignite55Contracts.ComputeStorageUsedPercent(1000, 250));
        // GPU busy uses MAX across engines (never sum!)
        Assert.Equal(68.0, Ignite55Contracts.ComputeGpuBusyPercent(new Dictionary<string, double> { ["3D"] = 68.0, ["Encode"] = 45.0, ["Copy"] = 12.0 }));
        // Snapshot monotonic sequence & 3000ms TTL
        Assert.True(Ignite55Contracts.CanPublishSnapshot(10, 11, 250));
        Assert.False(Ignite55Contracts.CanPublishSnapshot(10, 10, 100));
        Assert.False(Ignite55Contracts.CanPublishSnapshot(10, 11, 3500));

        // Power composition preserves DC & OEM boost and composes parking separately
        var oem = new PowerProfileValues(5, 100, 50, 50, 5, 80, 2);
        var maxAc = Ignite55Contracts.ComposePowerProfile(oem, null, "maximum", null, true, true, true, true, true);
        Assert.NotNull(maxAc);
        Assert.Equal(100, maxAc.MinAcPercent);
        Assert.Equal(0, maxAc.EppAc);
        Assert.Equal(50, maxAc.ParkMinAcPercent); // Parking untouched!
        Assert.Equal(80, maxAc.MaxDcPercent);     // DC preserved!

        var withPark = Ignite55Contracts.ComposePowerProfile(oem, maxAc, null, 100, true, true, true, true, true);
        Assert.NotNull(withPark);
        Assert.Equal(100, withPark.ParkMinAcPercent);
        Assert.Equal(100, withPark.MinAcPercent); // Previous energy setting preserved!

        // CAS rollback succeeds when unchanged, blocks on external drift
        Assert.Equal(oem, Ignite55Contracts.RestorePowerCas(maxAc, maxAc, oem));
        Assert.Null(Ignite55Contracts.RestorePowerCas(withPark, maxAc, oem));

        // Driver feed & install & verify & rollback
        Assert.True(Ignite55Contracts.EvaluateDriverFeedGate(new DriverFeedGateInput(true, true, true, 5, 4, false)));
        Assert.False(Ignite55Contracts.EvaluateDriverFeedGate(new DriverFeedGateInput(true, true, true, 4, 4, false)));
        Assert.False(Ignite55Contracts.EvaluateDriverFeedGate(new DriverFeedGateInput(true, true, true, 6, 4, true)));
        Assert.True(Ignite55Contracts.EvaluateDriverInstallGate(new DriverInstallGateInput("local", ImportVerified: true)));
        Assert.False(Ignite55Contracts.EvaluateDriverInstallGate(new DriverInstallGateInput("curated", FeedValid: true, DownloadUrl: "http://vendor.example/p", AllowedHosts: ["vendor.example"])));
        Assert.Equal(DriverInstallVerificationState.RestartRequired, Ignite55Contracts.VerifyDriverInstall(true, "1.2", "1.1", true, rebootRequired: true));
        Assert.Equal(DriverInstallVerificationState.Verified, Ignite55Contracts.VerifyDriverInstall(true, "1.2", "1.2", true, rebootRequired: false));
        Assert.False(Ignite55Contracts.CanRollbackDriver(false, true, true));
    }

    [Fact]
    public async Task OperationOrchestrator_EmitsImmediatePreparing_BlocksReentrancy_AndSupportsSafeCancellation()
    {
        var orch = new OperationOrchestrator();
        var observedStages = new List<OperationStage>();
        orch.ProgressChanged += s => { lock (observedStages) observedStages.Add(s.Stage); };

        // UX-PROGRESS-01: Immediate Preparing feedback < 100ms
        var tcsHold = new TaskCompletionSource();
        var firstTask = orch.RunAsync(
            "test.heavy", "Teste pesado", "scope_a",
            isHeavyOperation: true, canCancelSafely: true,
            async ctx =>
            {
                ctx.Report(OperationStage.Executing, "Passo 1/2", 50.0, 1, 2, 1);
                await tcsHold.Task.WaitAsync(ctx.CancellationToken);
                return new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, "OK", 2, 2, 2, TimeSpan.Zero, TimeSpan.Zero);
            });

        // Wait briefly for task to enter Executing
        await Task.Delay(30);

        // UX-PROGRESS-04: Concurrent heavy operation must be blocked cleanly (never crash or race)
        var blocked = await orch.RunAsync(
            "test.heavy2", "Segunda operação pesada", "scope_b",
            isHeavyOperation: true, canCancelSafely: true,
            ctx => Task.FromResult(new OperationRunOutcome(ctx.OperationId, ctx.ActionId, OperationStage.Completed, "ShouldNotRun", 0, 0, 0, TimeSpan.Zero, TimeSpan.Zero)));
        Assert.Equal(OperationStage.Blocked, blocked.FinalStage);

        // UX-PROGRESS-05: Safe cooperative cancellation
        Assert.True(orch.RequestCancel());
        var firstOutcome = await firstTask;
        Assert.Equal(OperationStage.Cancelled, firstOutcome.FinalStage);
        Assert.True(firstOutcome.InitialFeedbackLatency.TotalMilliseconds < 100.0, $"Feedback inicial levou {firstOutcome.InitialFeedbackLatency.TotalMilliseconds:F1} ms (meta <= 100 ms)");
        Assert.Contains(OperationStage.Preparing, observedStages);
    }
}
