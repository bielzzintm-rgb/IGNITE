using System.Security.Cryptography;
using System.Text;
using Nexcore.Benchmark;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

public sealed class Ignite51HealthWindowsTests
{
    [Fact]
    public void VendorSensorProbe_ReadsRealGpuSensors_ZeroKernelDriver()
    {
        using var probe = new VendorSensorProbe();
        var result = probe.ProbePrimaryGpu("AMD Radeon RX 6650 XT");
        Assert.NotNull(result);
        Assert.False(string.IsNullOrWhiteSpace(result.CapabilityNote));
        if (result.OfficialRuntimeDetected && result.Vendor == "AMD")
        {
            Assert.True(result.TemperatureC.HasValue, $"Expected live AMD Overdrive8 temperature, got note: {result.CapabilityNote}");
            Assert.InRange(result.TemperatureC!.Value, 10.0, 120.0);
        }
    }

    [Fact]
    public void NativeEtwFpsSession_LifecycleStartAndStop_NoCrashOrLeak()
    {
        int observed = 0;
        using var etw = new NativeEtwFpsSession((_, _, _, _) => Interlocked.Increment(ref observed));
        var (started, errCode, msg) = etw.Start();
        Assert.False(string.IsNullOrWhiteSpace(msg));
        if (started)
        {
            Assert.True(etw.IsRunning);
            Thread.Sleep(150);
            etw.Stop();
            Assert.False(etw.IsRunning);
        }
        else
        {
            // Non-admin restricted environments return Win32 5 (ACCESS_DENIED) cleanly without crashing
            Assert.True(errCode > 0);
        }
    }

    [Fact]
    public void SecurityCenterProbe_ReadOnlyInspection_NeverMutatesHostSecurity()
    {
        var svc = new SecurityCenterProbeService();
        var inv = svc.InspectSecurityProviders();
        Assert.False(string.IsNullOrWhiteSpace(inv.WscHealthStatus));
        Assert.False(string.IsNullOrWhiteSpace(inv.OverallResidentSummary));
        Assert.NotNull(inv.Defender);
        var preflight = svc.CheckOfflineScanPreflight();
        Assert.False(string.IsNullOrWhiteSpace(preflight.BitLockerState));
    }

    [Fact]
    public void StorageDiagnostics_WmiNativeReadOnly_ReturnsRealVolumesAndSafeChkdskValidation()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite51_stor_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var queue = new MaintenanceQueueService(journal, $"Local\\IGNITE_TEST_STOR_{Guid.NewGuid():N}");
            var svc = new StorageDiagnosticsService(queue);
            var snap = svc.InspectStorageHealth();

            Assert.NotEmpty(snap.Volumes);
            Assert.Contains(snap.Volumes, v => v.DriveLetter.Equals("C:", StringComparison.OrdinalIgnoreCase));
            Assert.False(string.IsNullOrWhiteSpace(snap.BackupWarningText));

            var (okC, normC, _) = StorageDiagnosticsService.ValidateLocalNtfsVolume("c:");
            Assert.True(okC);
            Assert.Equal("C:", normC);

            var (okBad, _, _) = StorageDiagnosticsService.ValidateLocalNtfsVolume(@"\\server\share");
            Assert.False(okBad);
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void PostInfectionRecovery_ReadOnlyInventory_InspectsAllFiveSurfaces()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite51_post_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var svc = new PostInfectionRecoveryService(new StartupInventoryService(), new SecurityCenterProbeService(), journal);
            var report = svc.InspectPostInfectionSurfaces(unmitigatedDetectionsCount: 0);

            Assert.Equal(5, report.Surfaces.Count);
            Assert.False(report.SevereInfectionFlagged);
            Assert.False(report.PerformanceTuningSuspended);

            var severe = svc.InspectPostInfectionSurfaces(unmitigatedDetectionsCount: 2);
            Assert.True(severe.SevereInfectionFlagged);
            Assert.True(severe.PerformanceTuningSuspended);
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void MaintenanceQueue_GlobalLockMutualExclusionAndCrashReconciliation_Works()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite51_q_{Guid.NewGuid():N}.db");
        string mutexName = $"Local\\IGNITE_TEST_MUTEX_{Guid.NewGuid():N}";
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var q = new MaintenanceQueueService(journal, mutexName);

            // Simulate a crashed Running job left from prior run
            var crashed = MaintenanceJobRecord.Create("Repair", "repair.dism.scan", "Online", MaintenanceJobState.Running, 40, "Simulating crash");
            journal.UpsertMaintenanceJob(crashed);
            var reconciled = q.ReconcileInterruptedJobs();
            Assert.Single(reconciled);
            Assert.Equal(MaintenanceJobState.Interrupted, reconciled[0].State);

            // Acquire lock cleanly (bypassing host game/reboot state via explicit overrides for deterministic test)
            var first = q.TryAcquireHeavyJob("Scan", "security.clamav.scan.custom", "C:\\Temp",
                manual: true, authorized: true, overrideGameOrLive: false, overrideServicing: false, overridePendingReboot: false);
            Assert.True(first.Acquired);
            Assert.NotNull(first.LockLease);

            // Second concurrent attempt MUST be blocked!
            using (first.LockLease)
            {
                var second = q.TryAcquireHeavyJob("Repair", "repair.dism.check", "Online",
                    manual: true, authorized: true, overrideGameOrLive: false, overrideServicing: false, overridePendingReboot: false);
                Assert.False(second.Acquired);
                Assert.Equal("HEAVY_LOCK_BUSY", second.ReasonCode);
            }

            // Active game/live MUST block heavy job
            var gameBlocked = q.TryAcquireHeavyJob("Scan", "security.clamav.scan.full", "C:\\",
                manual: true, authorized: true, overrideGameOrLive: true, overrideServicing: false, overridePendingReboot: false);
            Assert.False(gameBlocked.Acquired);
            Assert.Equal("CONFLICT_ACTIVE", gameBlocked.ReasonCode);
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void QuarantineVault_EndToEndBenignSample_EncryptsAesGcmDpapiAndPurgesIrreversibly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ignite51_vault_e2e_{Guid.NewGuid():N}");
        string vaultDir = Path.Combine(tempDir, "vault");
        string dbPath = Path.Combine(tempDir, "journal.db");
        Directory.CreateDirectory(tempDir);

        try
        {
            // Strictly benign test payload — NEVER drops EICAR on host PC
            string samplePath = Path.Combine(tempDir, "benign_test_sample.txt");
            byte[] payload = Encoding.UTF8.GetBytes("IGNITE_BENIGN_QUARANTINE_TEST_SAMPLE_51_NOT_MALWARE");
            File.WriteAllBytes(samplePath, payload);
            string expectedSha = Convert.ToHexString(SHA256.HashData(payload));

            var finding = new ClamAvDetectionFinding(
                "scan-test-001", "ClamAV", "1.4.2", "daily v27512",
                samplePath, "IGNITE.Benign.UnitSample", expectedSha, payload.Length, DateTimeOffset.UtcNow);

            using var journal = new RecoveryJournalStore(dbPath);
            var vault = new QuarantineVaultService(journal, vaultDir);

            var res = vault.IsolateConfirmedFinding(
                finding,
                SecurityEngineCapabilityState.Ready,
                explicitItemConsent: true,
                authorizedScopeRoot: tempDir);

            Assert.True(res.Succeeded, res.Summary);
            Assert.Equal(QuarantineTransactionState.IsolatedVerified, res.State);
            Assert.False(File.Exists(samplePath)); // original safely removed after durable flush + revalidation
            Assert.NotNull(res.Record);
            Assert.True(File.Exists(res.Record!.VaultFilePath));
            Assert.EndsWith(".igq", res.Record.VaultFilePath, StringComparison.OrdinalIgnoreCase);

            // Verify container is encrypted (magic IGQ1, does NOT contain plaintext sample)
            byte[] encryptedBytes = File.ReadAllBytes(res.Record.VaultFilePath);
            Assert.Equal("IGQ1", Encoding.ASCII.GetString(encryptedBytes, 0, 4));
            Assert.DoesNotContain("IGNITE_BENIGN_QUARANTINE_TEST_SAMPLE", Encoding.UTF8.GetString(encryptedBytes));

            // Verify SQLite integrity
            var saved = journal.GetQuarantineRecordById(res.Record.VaultId);
            Assert.NotNull(saved);
            Assert.True(saved!.VerifyIntegrity());

            // Verify NO restore method exists on QuarantineVaultService (AC144)
            var restoreMethods = typeof(QuarantineVaultService).GetMethods()
                .Where(m => m.Name.Contains("Restore", StringComparison.OrdinalIgnoreCase))
                .ToList();
            Assert.Empty(restoreMethods);

            // Verify irreversible R2 purge
            var purgeDenied = vault.PurgeVaultItem(res.Record.VaultId, explicitIrreversibleConsent: false);
            Assert.False(purgeDenied.Succeeded);
            Assert.True(File.Exists(res.Record.VaultFilePath));

            var purgeOk = vault.PurgeVaultItem(res.Record.VaultId, explicitIrreversibleConsent: true);
            Assert.True(purgeOk.Succeeded);
            Assert.Equal(QuarantineTransactionState.Purged, purgeOk.State);
            Assert.False(File.Exists(res.Record.VaultFilePath));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
