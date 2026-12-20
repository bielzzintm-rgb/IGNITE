using System.Diagnostics;
using Microsoft.Win32;
using Nexcore.Benchmark;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

/// <summary>
/// Real Windows execution + independent readback + Compare-and-Swap rollback integration tests
/// executed strictly against isolated test scopes (sandboxed HKCU subkeys, temp folders, disposable child process)
/// so the user's host OS configuration is never altered (DEC-003).
/// </summary>
public sealed class Ignite40RealWindowsExecutionTests
{
    [Fact]
    public void ActionExecution_IsolatedHkcuStartupToggle_ExecutesVerifiesAndRollsBackViaCas()
    {
        string testId = Guid.NewGuid().ToString("N")[..10];
        string runSubKey = $@"Software\IGNITE\TestSandbox\Run_{testId}";
        string backupSubKey = $@"Software\IGNITE\TestSandbox\Backup_{testId}";
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_int_{testId}.db");

        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(runSubKey, writable: true))
            {
                k.SetValue("ContosoTestUpdater", "\"C:\\Program Files\\Contoso\\updater.exe\" --silent", RegistryValueKind.String);
                k.SetValue("SecurityHealth", "C:\\Windows\\System32\\SecurityHealthSystray.exe", RegistryValueKind.String);
            }

            using var journal = new RecoveryJournalStore(tempDb);
            var executor = CreateExecutor(journal);

            // 1. Protected SecurityHealth MUST be blocked
            var blocked = executor.ExecuteStartupToggle("SecurityHealth", enable: false, explicitUserConfirmed: true, runSubKey, backupSubKey);
            Assert.False(blocked.Executed);
            Assert.Equal(ActionLifecycleState.Blocked, blocked.State);

            // 2. Non-protected third-party item MUST disable + readback + persist ledger
            var disabled = executor.ExecuteStartupToggle("ContosoTestUpdater", enable: false, explicitUserConfirmed: true, runSubKey, backupSubKey);
            Assert.True(disabled.Executed);
            Assert.True(disabled.VerifiedByReadback);
            Assert.Equal(ActionLifecycleState.Persisted, disabled.State);
            Assert.NotNull(disabled.SnapshotId);

            // Independent registry verification
            using (var verifyRun = Registry.CurrentUser.OpenSubKey(runSubKey, writable: false))
            using (var verifyBackup = Registry.CurrentUser.OpenSubKey(backupSubKey, writable: false))
            {
                Assert.Null(verifyRun?.GetValue("ContosoTestUpdater"));
                Assert.NotNull(verifyBackup?.GetValue("ContosoTestUpdater"));
            }

            // 3. Compare-and-Swap Rollback restores exact value and verifies via readback
            var rolledBack = executor.RollbackSnapshotCompareAndSwap(disabled.SnapshotId!, runSubKey, backupSubKey);
            Assert.True(rolledBack.Executed);
            Assert.True(rolledBack.VerifiedByReadback);
            Assert.Equal(ActionLifecycleState.RolledBack, rolledBack.State);

            using (var verifyRestored = Registry.CurrentUser.OpenSubKey(runSubKey, writable: false))
            {
                Assert.Equal("\"C:\\Program Files\\Contoso\\updater.exe\" --silent", verifyRestored?.GetValue("ContosoTestUpdater")?.ToString());
            }
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(runSubKey, throwOnMissingSubKey: false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(backupSubKey, throwOnMissingSubKey: false); } catch { }
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void SessionAgent_SingleInstanceMutexAndOptInStartupReadback_WorkOnRealWindows()
    {
        string testId = Guid.NewGuid().ToString("N")[..10];
        string runSubKey = $@"Software\IGNITE\TestSandbox\AgentRun_{testId}";
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_agent_{testId}.db");

        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var power = new PowerPlanService();
            using var agent1 = new SessionAgentService(journal, power);
            using var agent2 = new SessionAgentService(journal, power);

            // Per-SID single instance mutex (AC77)
            Assert.True(agent1.TryAcquireSingleInstance(testId));
            Assert.False(agent2.TryAcquireSingleInstance(testId));

            // Opt-in startup toggle + independent readback + clean removal (AC78)
            var off0 = agent1.ReadStartupStatus(runSubKey);
            Assert.False(off0.IsRegistered);

            var on = agent1.SetStartupWithWindowsVerified(true, @"C:\Program Files\IGNITE\IGNITE.exe", runSubKey);
            Assert.True(on.IsRegistered);
            Assert.Contains("--tray", on.RegisteredCommand);

            var off1 = agent1.SetStartupWithWindowsVerified(false, @"C:\Program Files\IGNITE\IGNITE.exe", runSubKey);
            Assert.False(off1.IsRegistered);
            Assert.Null(off1.RegisteredCommand);
        }
        finally
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(runSubKey, throwOnMissingSubKey: false); } catch { }
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void WorkloadRules_DisposableChildProcess_AppliesVerifiesAndRestoresPriorityViaCas()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_wl_{Guid.NewGuid():N}.db");
        Process? child = null;
        try
        {
            child = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "PING.EXE"),
                Arguments = "-n 20 127.0.0.1",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });
            Assert.NotNull(child);
            Thread.Sleep(250);
            DateTime startUtc = child!.StartTime.ToUniversalTime();

            using var journal = new RecoveryJournalStore(tempDb);
            var workload = new WorkloadRulesService();
            var executor = CreateExecutor(journal, workload);

            // Apply real Win32 BelowNormal priority + readback
            var applied = executor.ExecuteWorkloadRule(child.Id, startUtc, WorkloadRuleActionKind.PriorityBelowNormal, explicitUserConfirmed: true);
            Assert.True(applied.Executed);
            Assert.True(applied.VerifiedByReadback);
            Assert.Equal(ActionLifecycleState.Verified, applied.State);

            child.Refresh();
            Assert.Equal(ProcessPriorityClass.BelowNormal, child.PriorityClass);

            // Apply real Win32 EcoQoS
            var eco = workload.ApplyRuleVerified(child.Id, startUtc, WorkloadRuleActionKind.EcoQoSEnable);
            Assert.True(eco.Succeeded);

            // Compare-and-Swap rollback restores original Normal priority
            var rolledBack = executor.RollbackSnapshotCompareAndSwap(applied.SnapshotId!);
            Assert.True(rolledBack.Executed);
            Assert.Equal(ActionLifecycleState.RolledBack, rolledBack.State);

            child.Refresh();
            Assert.Equal(ProcessPriorityClass.Normal, child.PriorityClass);

            // Forbidden live encoder/anti-cheat targets remain strictly blocked
            Assert.True(WorkloadRulesService.IsForbiddenWorkloadTarget("obs64", 1, isLiveEncoderProtected: true));
            Assert.True(WorkloadRulesService.IsForbiddenWorkloadTarget("vgc", 1, isLiveEncoderProtected: true));
            Assert.True(WorkloadRulesService.IsForbiddenWorkloadTarget("notepad", 0, isLiveEncoderProtected: false));
        }
        finally
        {
            try { if (child is not null && !child.HasExited) child.Kill(true); child?.Dispose(); } catch { }
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void VendorSensorProbe_AndDpapiRoundTrip_AndPresentMonBuffer_WorkCleanlyOnHost()
    {
        // 1. Vendor GPU sensor probe (System32-only, zero kernel driver)
        using var probe = new VendorSensorProbe();
        using var hw = new HardwareMetricsProvider(new SystemInventoryProvider());
        var gpus = hw.SampleGpus();
        var primary = gpus.Count > 0 ? gpus[0] : null;
        var probeRes = probe.ProbePrimaryGpu(primary?.Name);
        Assert.NotNull(probeRes);
        Assert.False(string.IsNullOrWhiteSpace(probeRes.CapabilityNote));

        // 2. DPAPI (CryptProtectData / CryptUnprotectData) local secret round-trip
        const string secret = "IgniteObsLocalSecret!2026";
        string encrypted = AdvancedDiagnosticsService.ProtectUserSecretBase64(secret);
        Assert.NotEqual(secret, encrypted);
        Assert.Equal(secret, AdvancedDiagnosticsService.UnprotectUserSecretBase64(encrypted));

        // 3. PresentMon external sample buffer preliminary vs stable classification
        using var pm = new PresentMonLiveCaptureService();
        var snap500 = pm.LoadExternalSamples("TestGame", Enumerable.Repeat(8.0, 500).ToList());
        Assert.True(snap500.IsPreliminary);
        Assert.Equal(125.0, snap500.PresentedFps!.Value, precision: 1);

        var snap1000 = pm.LoadExternalSamples("TestGame", Enumerable.Repeat(8.0, 1000).ToList());
        Assert.False(snap1000.IsPreliminary);
        Assert.Equal(1000, snap1000.SampleCount);
    }

    private static ActionExecutionService CreateExecutor(RecoveryJournalStore journal, WorkloadRulesService? workload = null) =>
        new(
            new PowerPlanService(),
            new StartupInventoryService(),
            new StorageCleanupService(),
            new AppInventoryService(),
            workload ?? new WorkloadRulesService(),
            new SystemInventoryProvider(),
            journal);
}
