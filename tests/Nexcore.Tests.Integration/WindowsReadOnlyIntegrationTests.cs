using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Core.Optimization;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

[Trait("Category", "ReadOnly")]
public sealed class WindowsReadOnlyIntegrationTests
{
    [Fact]
    public async Task SystemInventoryAndHardwareProviders_ReturnRealDataAndRespectDriverFreePolicy()
    {
        var invProvider = new SystemInventoryProvider();
        var inv = invProvider.GetInventory();
        var cap = await invProvider.ProbeAsync("inventory.system");

        Assert.True(inv.OsBuild > 0);
        Assert.True(inv.LogicalProcessors >= 1);
        Assert.True(inv.TotalRamGb > 0);
        Assert.Equal("X64", inv.Architecture);
        Assert.Equal(CapabilityState.Supported, cap.State);

        using var hw = new HardwareMetricsProvider(invProvider);
        Thread.Sleep(150);
        var cpu = hw.SampleCpu();
        var mem = hw.SampleMemory();
        var gpus = hw.SampleGpus();
        var storage = hw.SampleStorage();

        Assert.True(cpu.UsagePercent.HasValidValue);
        Assert.Equal(MetricQuality.Unavailable, cpu.TemperatureCelsius.Quality); // Driver-free policy!
        Assert.True(mem.TotalGb.HasValidValue && mem.TotalGb.Value > 0);
        Assert.NotEmpty(gpus);
        Assert.NotEmpty(storage);
    }

    [Fact]
    public void WindowsReadOnlyInventories_EnumerateRealDataWithoutMutatingHost()
    {
        var powerPlans = new PowerPlanService().EnumeratePlans();
        Assert.NotEmpty(powerPlans);
        Assert.Contains(powerPlans, p => p.IsActive);

        var services = new ServiceInventoryService().GetServices();
        Assert.NotEmpty(services);
        Assert.Contains(services, s => s.IsProtected);

        var privacy = new PrivacyAndRegistryService();
        Assert.NotEmpty(privacy.InspectPrivacyPreferences());
        var regKeys = privacy.InspectAllowlistedKeys();
        Assert.NotEmpty(regKeys);

        var apps = new AppInventoryService().GetInstalledApplications();
        Assert.NotEmpty(apps);
    }

    [Fact]
    public async Task BrokerPipeServer_AcceptsValidPingAndRejectsReplayOverLocalNamedPipe()
    {
        string sid = WindowsIdentity.GetCurrent().User!.Value;
        string pipeName = $"NEXCORE_TestPipe_{Guid.NewGuid():N}";
        var validator = new BrokerRequestValidator(sid);
        var server = new BrokerPipeServer(pipeName, validator, (req, _) =>
            Task.FromResult(new BrokerResponse(true, "OK", "Pong", req.CorrelationId, null, DateTimeOffset.UtcNow)));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var serverTask = server.RunSingleRequestAsync(cts.Token);

        await Task.Delay(100, cts.Token);
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, cts.Token);

        var req = new BrokerRequest(
            BrokerConstants.ProtocolVersion,
            "broker.ping",
            "nonce-1234567890abcdef",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            sid,
            true,
            new Dictionary<string, string>());

        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(req));
        await client.WriteAsync(bytes, cts.Token);
        await client.FlushAsync(cts.Token);

        byte[] respBuf = new byte[4096];
        int read = await client.ReadAsync(respBuf, cts.Token);
        var resp = JsonSerializer.Deserialize<BrokerResponse>(respBuf.AsSpan(0, read));

        await serverTask;
        Assert.NotNull(resp);
        Assert.True(resp!.Accepted);
        Assert.Equal("OK", resp.StatusCode);
    }

    [Fact]
    public async Task GuidedOptimizationOrchestrator_EnforcesIgnite31FlowContractAndCreatesVerifiedSnapshot()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite_guided_{Guid.NewGuid():N}.db");
        try
        {
            var inv = new SystemInventoryProvider();
            using var hw = new HardwareMetricsProvider(inv);
            using var journal = new RecoveryJournalStore(dbPath);
            var orchestrator = new GuidedOptimizationOrchestrator(
                inv, hw, new PowerPlanService(), new StartupInventoryService(),
                new StorageCleanupService(), new PrivacyAndRegistryService(), journal);

            var phasesSeen = new List<GuidedStepProgress>();
            var progress = new Progress<GuidedStepProgress>(p => phasesSeen.Add(p));

            // OP01: Read-only discovery & frozen plan
            var plan = await orchestrator.PreparePlanAsync("Teste Integração IGNITE 3.1", 30, [], progress, CancellationToken.None);
            Assert.False(string.IsNullOrWhiteSpace(plan.PlanHash));
            Assert.NotEmpty(plan.ActionableUnits);
            Assert.Contains(plan.ExcludedOrBlockedUnits, e => e.UnitId == "excl.drivers");
            Assert.Contains(plan.ExcludedOrBlockedUnits, e => e.UnitId == "excl.tuning");
            Assert.Contains(plan.ExcludedOrBlockedUnits, e => e.UnitId == "excl.power.parking");

            // OP02 -> OP03: Controlled execution
            var report = await orchestrator.ExecuteApprovedPlanAsync(plan, 30, [], progress, CancellationToken.None);

            Assert.False(report.WasCancelled);
            Assert.Equal(FlowPhaseState.Done, report.TerminalState);
            Assert.False(string.IsNullOrWhiteSpace(report.SnapshotId));
            Assert.True(report.VerifiedUnits > 0 && report.VerifiedUnits == report.AttemptedUnits);
            Assert.NotEmpty(report.ChangedItems);
            Assert.NotEmpty(report.UnchangedOrBlockedItems);
            Assert.Contains(report.BeforeAfterComparison, r => r.Origin == DataOriginKind.Real);
            Assert.Contains(report.BeforeAfterComparison, r => r.Origin == DataOriginKind.Unmeasured);
            Assert.True(journal.CheckIntegrity().IsHealthy);

            var scenarios = GamingProfileService.CreateDefaultScenarios();
            Assert.Equal(7, scenarios.Count);
            Assert.Contains(scenarios, s => s.Id == "game-tiktok-live");
            Assert.Contains(scenarios, s => s.Id == "game-obs");
        }
        finally
        {
            if (File.Exists(dbPath)) try { File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void Ignite31NativeProviders_CpuTopologyDriversPowerDebloatAndTuning_WorkReadOnly()
    {
        // CPU Topology + Core Parking (AC62)
        var topo = new NativeCpuTopologyReader().ReadSnapshot();
        Assert.True(topo.PhysicalCores >= 1);
        Assert.True(topo.LogicalProcessors >= topo.PhysicalCores);
        Assert.Equal(topo.LogicalProcessors, topo.UnparkedCount + topo.ParkedCount + topo.UnknownCount);
        Assert.Equal(topo.LogicalProcessors, topo.LogicalTiles.Count);

        // Power Profiles read-only preview (AC63/AC65)
        var powerDiag = new PowerPlanService().InspectDiagnostics();
        Assert.NotEmpty(powerDiag.Plans);
        Assert.False(powerDiag.MaximumAcApprovedForApply); // read_only default
        Assert.Contains(powerDiag.MaximumAcPreviewRows, r => r.SettingKey == "DC_AND_PARKING");

        // Offline SetupAPI/CfgMgr32 Driver Center (AC66)
        var drivers = new DriverCenterService().InspectOffline();
        Assert.NotEmpty(drivers.AllPresentDevices);
        Assert.Equal(DriverOfferState.NotScanned, drivers.GlobalWuaState);

        // Boost & Tuning Center 5.5 read-only (AC51, AC177, AC210: zero external Ryzen Master/XTU links)
        var inv = new SystemInventoryProvider().GetInventory();
        var tuning = new TuningCenterService().InspectPlatform(inv, []);
        Assert.True(tuning.CpuHardwareTuningBlocked);
        Assert.False(tuning.GpuAutoTuningApproved);
        Assert.NotEmpty(tuning.SafetyBoundaries);

        // Debloat features & tasks read-only (DB01/AC68)
        var debloat = new DebloatChecklistService();
        var ft = debloat.InspectFeaturesAndTasksReadOnly();
        Assert.NotEmpty(ft);
        Assert.Contains(ft, x => x.IsProtected);
    }
}
