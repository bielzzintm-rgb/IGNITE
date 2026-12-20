using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Core.Navigation;
using Nexcore.Recovery;
using Xunit;

namespace Nexcore.Tests.Unit;

public sealed class Ignite40ContractsAndLedgerTests
{
    [Fact]
    public void CanReapply_AllowsApprovedR1WithAllEvidence_AndBlocksNeverReapply()
    {
        var policy = BackgroundPolicyConfig.Default;
        var allTrue = new ReapplyEvidence(true, true, true, true, true, true);

        Assert.True(Ignite40Contracts.CanReapply("power.plan.switch", policy, allTrue));
        Assert.True(Ignite40Contracts.CanReapply("power.profile.maximum", policy, allTrue));
        Assert.True(Ignite40Contracts.CanReapply("power.parking.profile", policy, allTrue));
        Assert.True(Ignite40Contracts.CanReapply("gaming.rules.apply", policy, allTrue));

        // Never-reapply actions MUST ALWAYS be blocked even if all evidence bits are true
        Assert.False(Ignite40Contracts.CanReapply("gpu.vendor.tuning.auto", policy, allTrue));
        Assert.False(Ignite40Contracts.CanReapply("drivers.update.selected", policy, allTrue));
        Assert.False(Ignite40Contracts.CanReapply("apps.uninstall.official", policy, allTrue));
        Assert.False(Ignite40Contracts.CanReapply("storage.temp.confirmed", policy, allTrue));
        Assert.False(Ignite40Contracts.CanReapply("app.update.install", policy, allTrue));

        // Any missing evidence bit blocks reapply
        Assert.False(Ignite40Contracts.CanReapply("power.plan.switch", policy, allTrue with { OptIn = false }));
        Assert.False(Ignite40Contracts.CanReapply("power.plan.switch", policy, allTrue with { CasMatches = false }));
        Assert.False(Ignite40Contracts.CanReapply("power.plan.switch", policy, allTrue with { NoConflict = false }));
    }

    [Fact]
    public void IsGpuTuningAllowed_FailClosedAndBlocksCpuBootOneClickFirmware()
    {
        var defaultPolicy = TuningPolicyConfig.DefaultFailClosed;
        var approvedPolicy = defaultPolicy with
        {
            ApprovedOperations = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "official_gpu_preset", "official_gpu_auto" }
        };

        var validCap = new GpuTuningCapabilityEvidence("official_gpu_preset", true, true, true, true, true, true);

        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(defaultPolicy, validCap));
        Assert.True(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { Cpu = true }));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { OnBoot = true }));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { OneClick = true }));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { Manual = true }));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { Firmware = true }));
        Assert.False(Ignite40Contracts.IsGpuTuningAllowed(approvedPolicy, validCap with { ThermalSensor = false }));
    }

    [Fact]
    public void CanInstallDriver_RequiresAll9PositiveGatesAndZeroNegativeGates()
    {
        var failClosed = DriverPolicyConfig.DefaultFailClosed;
        var approved = new DriverPolicyConfig(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "drivers.update.selected" });
        var ev = new DriverInstallEvidence(true, true, true, true, true, true, true, true, true);

        Assert.False(Ignite40Contracts.CanInstallDriver(ev, failClosed));
        Assert.True(Ignite40Contracts.CanInstallDriver(ev, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { Firmware = true }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { Force = true }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { BootCritical = true }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { Ambiguous = true }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { AutoInstall = true }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { NoGameLive = false }, approved));
        Assert.False(Ignite40Contracts.CanInstallDriver(ev with { OneItem = false }, approved));
    }

    [Fact]
    public void CalculateFramesV4_ComputesDeterministicMetricsAndPreliminaryBoundary()
    {
        Assert.Null(Ignite40Contracts.CalculateFramesV4([16.6]));
        Assert.Null(Ignite40Contracts.CalculateFramesV4([16.6, double.NaN]));
        Assert.Null(Ignite40Contracts.CalculateFramesV4([16.6, -1.0]));

        double[] samples999 = Enumerable.Repeat(10.0, 999).ToArray();
        var m999 = Ignite40Contracts.CalculateFramesV4(samples999);
        Assert.NotNull(m999);
        Assert.True(m999!.Preliminary);
        Assert.Equal(100.0, m999.Fps, precision: 3);
        Assert.Equal(10.0, m999.P99Ms, precision: 3);
        Assert.Equal(100.0, m999.OnePercentLowFps, precision: 3);

        double[] samples1000 = Enumerable.Repeat(10.0, 990).Concat(Enumerable.Repeat(20.0, 10)).ToArray();
        var m1000 = Ignite40Contracts.CalculateFramesV4(samples1000);
        Assert.NotNull(m1000);
        Assert.False(m1000!.Preliminary);
        Assert.Equal(50.0, m1000.OnePercentLowFps, precision: 3);
    }

    [Fact]
    public void ParseSemVerStable_EnforcesStrictStableFormat()
    {
        Assert.Equal(new SemVerStable(4, 1, 0), Ignite40Contracts.ParseSemVerStable("4.1.0"));
        Assert.Null(Ignite40Contracts.ParseSemVerStable("4.1.0-dev"));
        Assert.Null(Ignite40Contracts.ParseSemVerStable("v4.1.0"));
        Assert.Null(Ignite40Contracts.ParseSemVerStable("04.1.0"));
        Assert.Null(Ignite40Contracts.ParseSemVerStable("4.1"));
    }

    [Fact]
    public void RecoveryJournalStore_ActionLedgerDriftAndOnlineSqliteBackup_WorkEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ignite40_ledger_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string dbPath = Path.Combine(tempDir, "ignite_journal.db");
            string backupPath = Path.Combine(tempDir, "backup_online.db");

            using (var store = new RecoveryJournalStore(dbPath))
            {
                var entry = ActionLedgerEntry.Create(
                    "power.plan.switch", "power.scheme", "381b4222-f694-41f0-9685-ff5bb260df2e",
                    "S-1-5-21-TEST", "HWFP1234", "Supported", "abcdef012345",
                    DateTimeOffset.UtcNow, "prev-guid", "target-guid",
                    ActionDurability.PersistedNative, ActionLifecycleState.Verified,
                    "IGNITE-4.0", "target-guid", 0, "snap-001");

                Assert.True(entry.VerifyIntegrity());
                store.UpsertLedgerEntry(entry);

                // Reconcile matching value -> Persisted
                var persisted = store.ReconcileReadback(entry.LedgerKey, "target-guid");
                Assert.NotNull(persisted);
                Assert.Equal(ActionLifecycleState.Persisted, persisted!.LifecycleState);

                // Reconcile external drift -> Drifted
                var drifted = store.ReconcileReadback(entry.LedgerKey, "external-modified-guid");
                Assert.NotNull(drifted);
                Assert.Equal(ActionLifecycleState.Drifted, drifted!.LifecycleState);

                // Official SQLite Online Backup API (AC97)
                store.BackupDatabaseTo(backupPath);
            }

            Assert.True(File.Exists(backupPath));
            using var verifyBackup = new RecoveryJournalStore(backupPath);
            Assert.True(verifyBackup.CheckIntegrity().IsHealthy);
            var backedUpEntries = verifyBackup.GetLedgerEntries(10);
            Assert.Single(backedUpEntries);
            Assert.Equal(ActionLifecycleState.Drifted, backedUpEntries[0].LifecycleState);
            Assert.True(backedUpEntries[0].VerifyIntegrity());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void BrandMigration_UsesOnlineSqliteBackupAndRemainsIdempotent()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ignite40_mig_{Guid.NewGuid():N}");
        string legacyDir = Path.Combine(tempRoot, "NEXCORE");
        string igniteDir = Path.Combine(tempRoot, "IGNITE");
        Directory.CreateDirectory(Path.Combine(legacyDir, "recovery"));
        try
        {
            string legacyDb = Path.Combine(legacyDir, "recovery", "nexcore_journal.db");
            using (var legacyStore = new RecoveryJournalStore(legacyDb))
            {
                legacyStore.AppendJournal(Guid.NewGuid(), "settings.local", OperationState.Verified, null, "Legacy entry");
            }
            File.WriteAllText(Path.Combine(legacyDir, "settings.json"), "{\"theme\":0}");

            var first = BrandMigrationService.EnsureMigrated(legacyDir, igniteDir, RecoveryJournalStore.BackupSqliteDatabase);
            Assert.True(first.MigratedNow);
            Assert.True(File.Exists(Path.Combine(igniteDir, "recovery", "ignite_journal.db")));

            using (var migratedStore = new RecoveryJournalStore(Path.Combine(igniteDir, "recovery", "ignite_journal.db")))
            {
                Assert.True(migratedStore.CheckIntegrity().IsHealthy);
                Assert.Single(migratedStore.GetJournalEntries(10));
            }

            var second = BrandMigrationService.EnsureMigrated(legacyDir, igniteDir, RecoveryJournalStore.BackupSqliteDatabase);
            Assert.False(second.MigratedNow);
            Assert.True(second.AlreadyMigrated);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void NavigationRegistry40_Has9GroupedAreasFooterAnd25Modules()
    {
        Assert.Equal(11, NavigationRegistry.PrimaryAreas.Count);
        Assert.Equal("IconGamepad", NavigationRegistry.PrimaryAreas.Single(a => a.Id == "gaming").IconKey);
        Assert.Equal("IconNetwork", NavigationRegistry.PrimaryAreas.Single(a => a.Id == "network").IconKey);
        Assert.Equal("IconShieldCheck", NavigationRegistry.PrimaryAreas.Single(a => a.Id == "health").IconKey);
        Assert.Equal(3, NavigationRegistry.PrimaryAreas.Select(a => a.SidebarRegion).Distinct().Count());
        Assert.Equal(3, NavigationRegistry.FooterArea.ScreenIds.Count); // F18, F23, F25

        string[] requiredModules = ["F01", "F02", "F03", "F04", "F05", "F06", "F07", "F08", "F09", "F10",
            "F11", "F12", "F13", "F14", "F15", "F16", "F17", "F18", "F19", "F20",
            "F21", "F22", "F23", "F24", "F25"];
        foreach (string id in requiredModules)
        {
            Assert.Contains(NavigationRegistry.Screens, s => s.Id == id);
        }
    }
}
