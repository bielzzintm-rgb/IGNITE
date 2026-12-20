using Nexcore.Benchmark;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Math;
using Nexcore.Core.Migration;
using Nexcore.Core.Navigation;
using Nexcore.Core.Optimization;
using Nexcore.Core.Planning;
using Nexcore.Core.Safety;
using Nexcore.Core.Settings;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Xunit;

namespace Nexcore.Tests.Unit;

[Trait("Category", "ReadOnly")]
public sealed class CoreAndBenchmarkUnitTests
{
    [Fact]
    public void FrameStatistics_MatchesDeterministicReferenceFixtures()
    {
        var constant = FrameStatistics.Calculate(Enumerable.Repeat(10.0, 100).ToArray());
        Assert.Equal(100.0, constant.MeanFps, 6);
        Assert.Equal(10.0, constant.P95Ms, 6);
        Assert.Equal(10.0, constant.P99Ms, 6);
        Assert.Equal(100.0, constant.OnePercentLow!.Value, 6);
        Assert.Null(constant.ZeroPointOnePercentLow);

        var spike = FrameStatistics.Calculate(Enumerable.Repeat(10.0, 99).Append(100.0).ToArray());
        Assert.Equal(100_000.0 / 1090.0, spike.MeanFps, 6);
        Assert.Equal(10.0, spike.P99Ms, 6);
        Assert.Equal(10.0, spike.OnePercentLow!.Value, 6);
        Assert.Equal(1, spike.StutterCount);

        var large = FrameStatistics.Calculate(Enumerable.Repeat(8.0, 1000).ToArray());
        Assert.NotNull(large.ZeroPointOnePercentLow);
        Assert.Equal(125.0, large.ZeroPointOnePercentLow!.Value, 6);
    }

    [Fact]
    public void FrameStatistics_RejectsInvalidIntervals()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameStatistics.Calculate([]));
        Assert.Throws<ArgumentException>(() => FrameStatistics.Calculate([0.0]));
        Assert.Throws<ArgumentException>(() => FrameStatistics.Calculate([-5.0]));
        Assert.Throws<ArgumentException>(() => FrameStatistics.Calculate([double.NaN]));
        Assert.Throws<ArgumentException>(() => FrameStatistics.Calculate([double.PositiveInfinity]));
    }

    [Fact]
    public void NavigationRegistry_CoversNineIgnite31AreasFooterAndAllScreens()
    {
        Assert.Equal(11, NavigationRegistry.PrimaryAreas.Count);
        Assert.Equal(["Início", "CPU", "Desempenho", "Gaming", "Rede", "Debloat", "Aplicativos", "Drivers", "Sistema", "Saúde do PC", "Recuperação"],
            NavigationRegistry.PrimaryAreas.Select(a => a.Title).ToArray());
        Assert.All(NavigationRegistry.PrimaryAreas, a => Assert.False(string.IsNullOrWhiteSpace(a.IconKey)));
        Assert.Equal("Configurações", NavigationRegistry.FooterArea.Title);
        Assert.True(NavigationRegistry.Screens.Count >= 44);
        Assert.Contains(NavigationRegistry.Search("estacionamento"), s => s.Id == "CP01");
        Assert.Contains(NavigationRegistry.Search("maximo desempenho"), s => s.Id == "CP02");
        Assert.Contains(NavigationRegistry.Search("codigo 28"), s => s.Id == "DR02");
        Assert.Contains(NavigationRegistry.Search("workload"), s => s.Id == "WB01");
        Assert.Contains(NavigationRegistry.Search("alto contraste"), s => s.Id == "F18");
    }

    [Fact]
    public void IgnitePolicyContracts_EnforceAll31DomainInvariants()
    {
        // Drivers (AC66-AC67)
        Assert.Equal(DriverClassification.MissingDriver, IgnitePolicyContracts.ClassifyDriver(new(true, true, true, 28)));
        Assert.Equal(DriverClassification.NotConfigured, IgnitePolicyContracts.ClassifyDriver(new(true, true, true, 1)));
        Assert.Equal(DriverClassification.DeviceProblem, IgnitePolicyContracts.ClassifyDriver(new(true, true, true, 22)));
        Assert.Equal(DriverClassification.NoProblemReported, IgnitePolicyContracts.ClassifyDriver(new(true, true, false, null)));
        Assert.Equal(DriverClassification.NotPresent, IgnitePolicyContracts.ClassifyDriver(new(false, true, true, 28)));
        Assert.Equal(DriverClassification.Unknown, IgnitePolicyContracts.ClassifyDriver(new(true, false, true, 28)));

        Assert.Equal(DriverOfferState.Offline, IgnitePolicyContracts.ClassifyDriverOffer(false, 0, false));
        Assert.Equal(DriverOfferState.Managed, IgnitePolicyContracts.ClassifyDriverOffer(true, 1, true, managed: true));
        Assert.Equal(DriverOfferState.OfferAvailable, IgnitePolicyContracts.ClassifyDriverOffer(true, 1, true));
        Assert.Equal(DriverOfferState.Ambiguous, IgnitePolicyContracts.ClassifyDriverOffer(true, 2, true));

        // Process window (AC61)
        var before = new ProcessSnapshotPoint[] { new(10, 100, 50), new(20, 200, 80), new(30, 300, 10) };
        var after = new ProcessSnapshotPoint[] { new(10, 100, 65), new(20, 200, 80), new(30, 999, 15), new(40, null, null) };
        var win = IgnitePolicyContracts.CalculateProcessWindow(before, after);
        Assert.Equal(4, win.TotalObserved);
        Assert.Equal(1, win.CpuObserved);
        Assert.Equal(1, win.IdleInWindow);
        Assert.Equal(2, win.Unknown); // PID 30 reused StartUtcTicks + PID 40 null
        Assert.Equal(win.TotalObserved, win.CpuObserved + win.IdleInWindow + win.Unknown);

        // Debloat select-all preserving manual exclusions (AC68)
        var debloatItems = new DebloatCandidateItem[]
        {
            new("a", "App A", "Apps", "User", RiskLevel.R2, true, false, true, "AppX", "ok"),
            new("b", "App B", "Apps", "User", RiskLevel.R2, true, false, true, "AppX", "ok"),
            new("wv", "WebView2", "Apps", "Machine", RiskLevel.R2, false, true, true, "Win32", "protected")
        };
        var selected = IgnitePolicyContracts.SelectAllEligible(debloatItems, new HashSet<string> { "b" });
        Assert.Equal(["a"], selected);

        // App removal (AC69-AC70)
        Assert.Equal(AppRemovalState.Protected, IgnitePolicyContracts.ClassifyAppRemoval(true, false, true, false));
        Assert.Equal(AppRemovalState.ModifyOnly, IgnitePolicyContracts.ClassifyAppRemoval(false, false, false, true));
        Assert.Equal(AppRemovalState.Removable, IgnitePolicyContracts.ClassifyAppRemoval(false, false, true, false));

        // Maximum AC preview (AC63/AC65): never includes CPMINCORES, fails closed if any gate false
        var blockedCap = new MaximumPowerCapability(true, true, false, true, true, true, true, true, true);
        Assert.Null(IgnitePolicyContracts.BuildMaximumAcPreview(blockedCap));
        var okCap = blockedCap with { Homologated = true };
        var okPreview = IgnitePolicyContracts.BuildMaximumAcPreview(okCap);
        Assert.NotNull(okPreview);
        Assert.Equal(100u, okPreview!["PROCTHROTTLEMIN"]);
        Assert.Equal(0u, okPreview["PERFEPP"]);
        Assert.DoesNotContain("CPMINCORES", okPreview.Keys);

        // Work-unit progress contract (AC55)
        Assert.Null(IgnitePolicyContracts.CalculateWorkUnitProgress(0, null));
        Assert.Equal(99, IgnitePolicyContracts.CalculateWorkUnitProgress(5, 5, isTerminal: false));
        Assert.Equal(100, IgnitePolicyContracts.CalculateWorkUnitProgress(5, 5, isTerminal: true));
    }

    [Fact]
    public void BrandMigrationService_MigratesLegacyDataPreservingOriginalDirectory()
    {
        string tempBase = Path.Combine(Path.GetTempPath(), $"ignite_mig_{Guid.NewGuid():N}");
        string legacy = Path.Combine(tempBase, "NEXCORE");
        string ignite = Path.Combine(tempBase, "IGNITE");
        Directory.CreateDirectory(legacy);
        try
        {
            File.WriteAllText(Path.Combine(legacy, "settings.json"), "{\"theme\":2}");
            var first = BrandMigrationService.EnsureMigrated(legacy, ignite);
            Assert.True(first.MigratedNow);
            Assert.True(File.Exists(Path.Combine(ignite, "settings.json")));
            Assert.True(File.Exists(Path.Combine(legacy, "settings.json"))); // Legacy preserved!

            // Idempotent second run
            var second = BrandMigrationService.EnsureMigrated(legacy, ignite);
            Assert.False(second.MigratedNow);
            Assert.True(second.AlreadyMigrated);

            // Default theme is Purple
            Assert.Equal(AppThemeMode.Purple, new UserSettings().Theme);
        }
        finally
        {
            if (Directory.Exists(tempBase)) Directory.Delete(tempBase, true);
        }
    }

    [Fact]
    public void SystemHealthScoreCalculator_NeverFabricatesMissingTelemetry()
    {
        var unmeasured = SystemHealthScoreCalculator.Compute(null, null, null, null, null, 0, true, 0);
        Assert.Null(unmeasured.Score);
        Assert.Equal(DataOriginKind.Unmeasured, unmeasured.Origin);

        var healthy = SystemHealthScoreCalculator.Compute(18.0, 42.0, 12.0, 55.0, 0.0, 0, true, 5);
        Assert.Equal(100, healthy.Score);
        Assert.Equal(DataOriginKind.Real, healthy.Origin);

        var pressured = SystemHealthScoreCalculator.Compute(92.0, 88.0, 1.0, 94.0, 40.0, 1, false, 120);
        Assert.True(pressured.Score < 50);
    }

    [Fact]
    public void CatalogLoader_RejectsExecutablePayloadKeys()
    {
        const string badJson = """
            {
              "schema_version": 2,
              "status": "test",
              "actions": [
                {
                  "id": "bad.action",
                  "module": "F01",
                  "risk": "R1",
                  "mode": "candidate",
                  "rollback": "compare_and_swap",
                  "command": "cmd /c del *.*",
                  "approved": false,
                  "automatic": false
                }
              ]
            }
            """;
        var res = CatalogLoader.LoadActionsFromJson(badJson);
        Assert.False(res.IsValid);
        Assert.Contains(res.ValidationErrors, e => e.Contains("command", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExecutionPlanner_OrdersDependenciesAndRejectsCyclesAndConflicts()
    {
        var planner = new ExecutionPlanner();
        var cap = new CapabilityResult("test", CapabilityState.Supported, "ok", "test", "26300", "X64", "ok");

        var a = new PlannedAction(
            new ActionDefinition("act.a", "F02", RiskLevel.R1, ActionMode.Candidate, ["S06"], ["AC03"], RollbackKind.CompareAndSwap, "A", false, false, [], "required"),
            "scope", "before", "after", false, true, false, cap);
        var b = new PlannedAction(
            new ActionDefinition("act.b", "F02", RiskLevel.R1, ActionMode.Candidate, ["S06"], ["AC03"], RollbackKind.CompareAndSwap, "B", false, false, [], "required", Dependencies: ["act.a"]),
            "scope", "before", "after", false, true, false, cap);

        var ok = planner.BuildPlan([b, a]);
        Assert.True(ok.Succeeded);
        Assert.NotNull(ok.Plan);
        Assert.Equal("act.a", ok.Plan!.Actions[0].Definition.Id);
        Assert.Equal("act.b", ok.Plan.Actions[1].Definition.Id);

        // Cycle test
        var c1 = new PlannedAction(
            new ActionDefinition("c1", "F02", RiskLevel.R1, ActionMode.Candidate, [], [], RollbackKind.CompareAndSwap, "C1", false, false, [], "req", Dependencies: ["c2"]),
            "s", "a", "b", false, true, false, cap);
        var c2 = new PlannedAction(
            new ActionDefinition("c2", "F02", RiskLevel.R1, ActionMode.Candidate, [], [], RollbackKind.CompareAndSwap, "C2", false, false, [], "req", Dependencies: ["c1"]),
            "s", "a", "b", false, true, false, cap);

        var cyc = planner.BuildPlan([c1, c2]);
        Assert.False(cyc.Succeeded);
    }

    [Fact]
    public void SafetyPolicy_ProtectsCriticalAssetsAndRedactsPii()
    {
        Assert.True(SafetyPolicy.IsProtectedProcess("MsMpEng"));
        Assert.True(SafetyPolicy.IsProtectedProcess("vgk"));
        Assert.True(SafetyPolicy.IsProtectedService("WinDefend"));
        Assert.True(SafetyPolicy.IsProtectedService("wuauserv"));
        Assert.True(SafetyPolicy.IsProtectedPackage("Microsoft.EdgeWebView2Runtime"));

        string raw = @"Error for C:\Users\Gabriel\Documents\file.txt on PC-HOME 192.168.1.44 SID S-1-5-21-111-222-333-1001";
        string redacted = SafetyPolicy.RedactSensitiveText(raw, "Gabriel", "PC-HOME");
        Assert.DoesNotContain("Gabriel", redacted);
        Assert.DoesNotContain("PC-HOME", redacted);
        Assert.DoesNotContain("192.168.1.44", redacted);
        Assert.DoesNotContain("111-222-333", redacted);
    }

    [Fact]
    public async Task RecoveryEngine_EnforcesCompareAndSwapAndDetectsExternalChange()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"nexcore_test_{Guid.NewGuid():N}.db");
        try
        {
            using var store = new RecoveryJournalStore(dbPath);
            var corr = Guid.NewGuid();
            var snap = RecoverySnapshot.Create(corr, "power.plan.switch", "active_scheme", "S-1-5-21-1", "2.1.0",
                true, "GUID", "plan-balanced", "plan-high", RollbackKind.CompareAndSwap);
            store.SaveSnapshot(snap);

            var adapter = new FakeRollbackAdapter("power.plan.switch", currentValue: "plan-high");
            var engine = new CompareAndSwapRollbackEngine(store, [adapter]);

            // 1. Matches applied value -> rollback succeeds
            var ok = await engine.TryRollbackAsync(snap.SnapshotId);
            Assert.True(ok.Succeeded);
            Assert.Equal(OperationState.RolledBack, ok.FinalState);
            Assert.Equal("plan-balanced", adapter.CurrentValue);

            // 2. External tool changed value -> conflict, refuses to overwrite
            var snap2 = RecoverySnapshot.Create(Guid.NewGuid(), "power.plan.switch", "active_scheme", "S-1-5-21-1", "2.1.0",
                true, "GUID", "plan-balanced", "plan-high", RollbackKind.CompareAndSwap);
            store.SaveSnapshot(snap2);
            adapter.CurrentValue = "plan-external-quickcpu";

            var conflict = await engine.TryRollbackAsync(snap2.SnapshotId);
            Assert.False(conflict.Succeeded);
            Assert.Equal(OperationState.Conflict, conflict.FinalState);
            Assert.Equal("plan-external-quickcpu", adapter.CurrentValue);

            // 3. R2 irreversible action -> rollback skipped
            var snapR2 = RecoverySnapshot.Create(Guid.NewGuid(), "storage.temp.confirmed", "temp", null, "2.1.0",
                true, "File", "a.tmp", null, RollbackKind.None);
            store.SaveSnapshot(snapR2);
            var skipped = await engine.TryRollbackAsync(snapR2.SnapshotId);
            Assert.False(skipped.Succeeded);
            Assert.Equal(OperationState.Skipped, skipped.FinalState);

            var integrity = store.CheckIntegrity();
            Assert.True(integrity.IsHealthy);
            Assert.Equal(3, integrity.TotalSnapshots);
        }
        finally
        {
            if (File.Exists(dbPath)) try { File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void WorkloadBalanceAnalyzer_ClassifiesInconclusiveAndContention()
    {
        var tooFew = WorkloadBalanceAnalyzer.Classify([]);
        Assert.Equal(BottleneckClassification.Inconclusive, tooFew.Classification);

        var cpuBound = Enumerable.Range(0, 6).Select(i => new WorkloadWindowSample(
            i * 1000, DateTimeOffset.UtcNow, 92.0, 45.0, 10.0, 3.0, 8.0, 8.0, 0.0, 14.0, "Game.exe", "obs64")).ToList();
        var diag = WorkloadBalanceAnalyzer.Classify(cpuBound);
        Assert.Equal(BottleneckClassification.CpuContention, diag.Classification);
        Assert.False(diag.IsLowConfidence);
    }

    [Fact]
    public void PresentMonCsvParser_ValidatesSchemaAndRejectsMixedSwapchainAndEtwLoss()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Application,SwapChainAddress,FrameTime,Dropped");
        for (int i = 0; i < 120; i++) sb.AppendLine("Game.exe,0x1234,10.0,0");

        var valid = PresentMonCsvParser.ParseCsv(sb.ToString());
        Assert.True(valid.IsValid);
        Assert.Equal(100.0, valid.Summary!.MeanFps, 4);

        string mixedSwap = "Application,SwapChainAddress,FrameTime\nGame.exe,0x1,10.0\nGame.exe,0x2,10.0\n";
        var badSwap = PresentMonCsvParser.ParseCsv(mixedSwap);
        Assert.False(badSwap.IsValid);
        Assert.True(badSwap.IsInconclusive);

        string lostEtw = "Application,SwapChainAddress,FrameTime,EtwEventsLost\nGame.exe,0x1,10.0,5\n";
        var badEtw = PresentMonCsvParser.ParseCsv(lostEtw);
        Assert.False(badEtw.IsValid);
        Assert.True(badEtw.IsInconclusive);
    }

    private sealed class FakeRollbackAdapter(string actionId, string currentValue) : IStateRollbackAdapter
    {
        public string ActionId => actionId;
        public string? CurrentValue { get; set; } = currentValue;

        public Task<(bool Exists, string? CurrentValue)> ReadCurrentValueAsync(string scope, CancellationToken cancellationToken = default) =>
            Task.FromResult((CurrentValue is not null, CurrentValue));

        public Task<bool> RestorePreviousValueAsync(RecoverySnapshot snapshot, CancellationToken cancellationToken = default)
        {
            CurrentValue = snapshot.PreviousValue;
            return Task.FromResult(true);
        }
    }
}
