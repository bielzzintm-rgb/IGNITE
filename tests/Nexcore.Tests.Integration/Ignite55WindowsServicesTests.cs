using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;
using Nexcore.Monitor;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

public sealed class Ignite55WindowsServicesTests
{
    [Fact]
    public void SynchronizedTelemetryPipeline_SeparatesPhysicalDiskActivityFromStorageOccupancy_WithMonotonicSeq()
    {
        var inv = new SystemInventoryProvider();
        using var hw = new HardwareMetricsProvider(inv);
        var procs = new ProcessMonitorProvider();
        using var monitor = new AdaptiveMonitorService(hw, procs);

        // First sample warms up PDH counters; second sample produces monotonic sequence > 1
        var f1 = monitor.CaptureNow(includeHeavyLists: false);
        Thread.Sleep(250);
        var f2 = monitor.CaptureNow(includeHeavyLists: true);

        Assert.True(f2.Sequence > f1.Sequence);
        Assert.Equal(f1.Epoch, f2.Epoch);
        Assert.NotEmpty(f2.Storage);
        Assert.True(f2.Storage[0].TotalGb > 0);

        monitor.RecordUiRenderLatency(12.5, 4.2);
        var diag = monitor.GetDiagnostics();
        Assert.Equal(2, diag.PublishedCount);
        Assert.Equal(12.5, diag.P95AgeMs);
        Assert.Equal(4.2, diag.P95RenderMs);

        // Volume-to-physical-disk IOCTL map must map OS drive on standard Windows
        var map = NativePdhDiskAndCpuReader.BuildVolumeToPhysicalDiskMap();
        Assert.NotNull(map);
    }

    [Fact]
    public void NativeCpuBoost_And_IndependentDriverSources_And_NetworkAdapters_ProbeRealWindowsReadOnly()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite55_int_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);

            // 1. Native CPU Boost read-only probe & preview (AC177-AC180)
            var boost = new NativeCpuBoostService(journal);
            var cap = boost.InspectCapabilities();
            Assert.NotEqual(Guid.Empty, cap.ActiveSchemeGuid);
            var preview = boost.BuildPreview(CpuBoostPresetKind.AdaptiveAc, cap);
            Assert.Contains("não altera multiplicador", preview.PolicyStatement, StringComparison.OrdinalIgnoreCase);
            Assert.NotEmpty(preview.Changes);

            // 2. Independent driver sources (AC186-AC188: curated feed honest 'Não configurado', local available, WUA optional)
            var driverSources = new IndependentDriverCatalogService();
            var sources = driverSources.InspectSources();
            Assert.Equal(3, sources.Count);
            Assert.Contains(sources, s => s.SourceId == "curated" && !s.IsConfigured && s.StateLabel == "Não configurado");
            Assert.Contains(sources, s => s.SourceId == "local" && s.IsConfigured);
            Assert.Contains(sources, s => s.SourceId == "wua" && s.IsOptional);

            // 3. Network adapters real read-only probe (AC153)
            var net = new NetworkDnsService(journal);
            var adapters = net.InspectAdapters();
            Assert.NotNull(adapters);

            // 4. Local Game Library discovery read-only (AC165)
            var games = new GameLibraryService(journal);
            var discovered = games.DiscoverLocalGames();
            Assert.NotNull(discovered);

            // 5. Optional Windows Services conservative curator (DEB-SAFE-01..03)
            var optSvc = new OptionalServicesDebloatService(journal);
            var candidates = optSvc.InspectRecommendedCandidates();
            // Protected services must NEVER appear in the optional allowlist
            Assert.DoesNotContain(candidates, c => c.ServiceName.Equals("wuauserv", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(candidates, c => c.ServiceName.Equals("WinDefend", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(candidates, c => c.ServiceName.Equals("DiagTrack", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(candidates, c => c.ServiceName.Equals("vgc", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TryDeleteDb(dbPath);
        }
    }

    [Fact]
    public void RecoveryJournalStore_55Tables_PersistAndVerifyIntegrity()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite55_tables_{Guid.NewGuid():N}.db");
        try
        {
            using var store = new RecoveryJournalStore(dbPath);
            store.UpsertGameProfile(GameProfileRecord.Create(
                "steam-730", "Counter-Strike 2", "Steam", @"C:\Games\cs2.exe", "ABC123",
                true, false, "Normal", true, false, "Observação"));
            store.UpsertDnsChangeRecord(DnsChangeRecord.Create(
                Guid.NewGuid().ToString("D"), "Ethernet", "IPv4", true, "192.168.1.1", "", "1.1.1.1,1.0.0.1", "cloudflare_standard", "Verified"));
            store.UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord.Create(
                "MapsBroker", "Gerenciador de Mapas Baixados", 2, true, 3, false, "10.0.22631", "Verified"));

            Assert.Single(store.GetGameProfiles());
            Assert.Single(store.GetDnsChangeHistory());
            Assert.Single(store.GetServiceDebloatSnapshots());
            Assert.True(store.CheckIntegrity().IsHealthy);
        }
        finally
        {
            TryDeleteDb(dbPath);
        }
    }

    private static void TryDeleteDb(string dbPath)
    {
        try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        try { if (File.Exists(dbPath + "-wal")) File.Delete(dbPath + "-wal"); } catch { }
        try { if (File.Exists(dbPath + "-shm")) File.Delete(dbPath + "-shm"); } catch { }
    }
}
