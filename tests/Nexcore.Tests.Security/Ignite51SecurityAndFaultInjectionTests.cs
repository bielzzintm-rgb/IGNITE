using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Security;

public sealed class Ignite51SecurityAndFaultInjectionTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, nint lpSecurityAttributes);

    private static (string TempDir, string SamplePath, ClamAvDetectionFinding Finding) CreateBenignFixture()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ignite51_sec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string samplePath = Path.Combine(tempDir, "benign_fault_sample.dat");
        byte[] content = Encoding.UTF8.GetBytes($"IGNITE_BENIGN_FAULT_SAMPLE_{Guid.NewGuid():N}");
        File.WriteAllBytes(samplePath, content);
        string sha = Convert.ToHexString(SHA256.HashData(content));
        var finding = new ClamAvDetectionFinding(
            "scan-sec-1", "ClamAV", "1.4.2", "daily v27512",
            samplePath, "IGNITE.FaultTest.Benign", sha, content.Length, DateTimeOffset.UtcNow);
        return (tempDir, samplePath, finding);
    }

    [Fact]
    public void QuarantineFaultInjection_JournalCopyFlushAndToctouSwap_FailClosedAndPreserveOriginal()
    {
        var (tempDir, samplePath, finding) = CreateBenignFixture();
        string dbPath = Path.Combine(tempDir, "journal.db");
        string vaultDir = Path.Combine(tempDir, "vault");

        try
        {
            using var journal = new RecoveryJournalStore(dbPath);

            // 1. Journal write failure -> Blocked, original preserved
            var vJournalFail = new QuarantineVaultService(journal, vaultDir, new QuarantineFaultInjectionHooks { FailJournalWrite = true });
            var r1 = vJournalFail.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir);
            Assert.Equal(QuarantineTransactionState.Blocked, r1.State);
            Assert.True(File.Exists(samplePath));

            // 2. Disk-full / encrypted copy failure -> Blocked, original preserved, no stray .igq
            var vCopyFail = new QuarantineVaultService(journal, vaultDir, new QuarantineFaultInjectionHooks { FailEncryptedCopy = true });
            var r2 = vCopyFail.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir);
            Assert.Equal(QuarantineTransactionState.Blocked, r2.State);
            Assert.True(File.Exists(samplePath));

            // 3. Durable flush failure -> Blocked, original preserved
            var vFlushFail = new QuarantineVaultService(journal, vaultDir, new QuarantineFaultInjectionHooks { FailDurableFlush = true });
            var r3 = vFlushFail.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir);
            Assert.Equal(QuarantineTransactionState.Blocked, r3.State);
            Assert.True(File.Exists(samplePath));

            // 4. TOCTOU race: attacker swaps target file right before removal -> MUST abort without deleting substitute!
            var vRace = new QuarantineVaultService(journal, vaultDir, new QuarantineFaultInjectionHooks
            {
                BeforePreRemovalIdentityRevalidation = p => File.WriteAllText(p, "SUBSTITUTE_INNOCENT_USER_FILE")
            });
            var r4 = vRace.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir);
            Assert.Equal(QuarantineTransactionState.Blocked, r4.State);
            Assert.Equal("PRE_REMOVAL_IDENTITY_MISMATCH", r4.ReasonCode);
            Assert.True(File.Exists(samplePath));
            Assert.Equal("SUBSTITUTE_INNOCENT_USER_FILE", File.ReadAllText(samplePath));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void QuarantineFaultInjection_RemovalFailure_ReturnsPartialWithDurableVaultCopy()
    {
        var (tempDir, samplePath, finding) = CreateBenignFixture();
        string dbPath = Path.Combine(tempDir, "journal.db");
        string vaultDir = Path.Combine(tempDir, "vault");

        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var vault = new QuarantineVaultService(journal, vaultDir, new QuarantineFaultInjectionHooks { FailOriginalRemoval = true });
            var res = vault.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir);

            Assert.Equal(QuarantineTransactionState.Partial, res.State);
            Assert.True(File.Exists(samplePath));
            Assert.NotNull(res.Record);
            Assert.True(File.Exists(res.Record!.VaultFilePath));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void QuarantineGate_RejectsHardlinkActiveLockNonClamAvStaleDbUncAdsAndProtectedSystemFiles()
    {
        var (tempDir, samplePath, finding) = CreateBenignFixture();
        string dbPath = Path.Combine(tempDir, "journal.db");
        string vaultDir = Path.Combine(tempDir, "vault");

        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var vault = new QuarantineVaultService(journal, vaultDir);

            // Non-ClamAV engine (YARA-X / Defender) MUST be rejected from IGNITE vault (AC140, AC147)
            var yaraFinding = finding with { EngineName = "YARA-X" };
            Assert.Equal(QuarantineTransactionState.Blocked,
                vault.IsolateConfirmedFinding(yaraFinding, SecurityEngineCapabilityState.Ready, true, tempDir).State);

            // Stale DB (> 48h => Limited) MUST block quarantine (AC136)
            Assert.Equal(QuarantineTransactionState.Blocked,
                vault.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Limited, true, tempDir).State);

            // Active/locked file MUST fail NotActive check
            using (var lockStream = new FileStream(samplePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var activeSnap = QuarantineVaultService.InspectFileIdentity(samplePath, finding.FileSha256, tempDir);
                Assert.False(activeSnap.Checks.NotActive);
            }

            // Hardlink (nNumberOfLinks == 2) MUST fail NoHardlink check!
            string hardlinkPath = Path.Combine(tempDir, "second_hardlink.dat");
            if (CreateHardLinkW(hardlinkPath, samplePath, nint.Zero))
            {
                var hlSnap = QuarantineVaultService.InspectFileIdentity(samplePath, finding.FileSha256, tempDir);
                Assert.False(hlSnap.Checks.NoHardlink);
                Assert.Equal(QuarantineTransactionState.Blocked,
                    vault.IsolateConfirmedFinding(finding, SecurityEngineCapabilityState.Ready, true, tempDir).State);
                File.Delete(hardlinkPath);
            }

            // Protected system file, UNC, and ADS MUST be blocked
            Assert.False(QuarantineVaultService.InspectFileIdentity(@"C:\Windows\System32\notepad.exe", "00", null).Checks.NoProtectedFile);
            Assert.False(QuarantineVaultService.InspectFileIdentity(@"\\server\share\file.exe", "00", null).Checks.NoUnc);
            Assert.False(QuarantineVaultService.InspectFileIdentity(samplePath + ":hiddenstream", finding.FileSha256, tempDir).Checks.NoAds);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ClamAvAndDismAndCleanup_AdversarialInputs_AllRejected()
    {
        // Forbidden ClamAV flags (--remove/--move/--copy/shell)
        Assert.True(Ignite51Contracts.ContainsForbiddenClamAvFlag(["--remove"]));
        Assert.True(Ignite51Contracts.ContainsForbiddenClamAvFlag(["--move=C:\\x"]));
        Assert.True(Ignite51Contracts.ContainsForbiddenClamAvFlag(["--copy=C:\\x"]));
        Assert.True(Ignite51Contracts.ContainsForbiddenClamAvFlag(["C:\\a && calc.exe"]));
        Assert.False(Ignite51Contracts.ContainsForbiddenClamAvFlag(
            ClamAvEngineService.BuildIsolatedClamScanArguments("C:\\db", [Path.GetTempPath()])));

        // Forbidden scan paths (UNC, device, ADS, traversal)
        Assert.False(ClamAvEngineService.ValidateScanTargetPath(@"\\evil\share").IsValid);
        Assert.False(ClamAvEngineService.ValidateScanTargetPath(@"\\.\PhysicalDrive0").IsValid);
        Assert.False(ClamAvEngineService.ValidateScanTargetPath(@"C:\Temp\a.txt:ads").IsValid);
        Assert.False(ClamAvEngineService.ValidateScanTargetPath(@"C:\Temp\..\Windows").IsValid);

        // Zip-slip archive path traversal rejection
        Assert.False(ClamAvEngineService.IsSafeArchiveEntryPath(@"C:\Staging", @"..\..\Windows\System32\evil.dll"));
        Assert.True(ClamAvEngineService.IsSafeArchiveEntryPath(@"C:\Staging", @"clamav\clamscan.exe"));

        // DISM /ResetBase forbidden (AC125)
        Assert.True(Ignite51Contracts.ContainsForbiddenDismCleanupFlag(["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/ResetBase"]));
        var cleanCmd = SelectiveCleanupService.BuildComponentStoreCommand(cleanup: true);
        Assert.False(Ignite51Contracts.ContainsForbiddenDismCleanupFlag(cleanCmd.ArgumentList));

        // Protected cleanup paths (Downloads, Documents, OneDrive, Defender, Quarantine, Security log)
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\Users\Admin\Downloads\setup.exe"));
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\Users\Admin\OneDrive\doc.docx"));
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\ProgramData\Microsoft\Windows Defender\Scans\a.bin"));
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\Users\Admin\AppData\Local\IGNITE\quarantine\a.igq"));
        Assert.False(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\Users\Admin\AppData\Local\IGNITE\temp\cache.tmp"));
    }

    [Fact]
    public async Task AdminBroker51_RejectsResetBaseUncAndOutOfOrderSfcRepair()
    {
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "S-1-5-21-0-0-0-1001";
        var validator = new BrokerRequestValidator(sid);

        var resetBaseReq = new BrokerRequest(
            BrokerConstants.ProtocolVersion, "storage.component.cleanup",
            "nonce-resetbase-1234567890", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
            new Dictionary<string, string> { ["explicitConsent"] = "true", ["extra"] = "/ResetBase" });
        var (vReset, _, codeReset, _) = validator.ValidateRequest(resetBaseReq);
        Assert.False(vReset);
        Assert.Equal("ERR_FORBIDDEN_FLAG", codeReset);

        var badVolReq = new BrokerRequest(
            BrokerConstants.ProtocolVersion, "storage.disk.scan",
            "nonce-badvol-1234567890", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
            new Dictionary<string, string> { ["explicitConsent"] = "true", ["driveLetter"] = @"C: /f /r" });
        var (vVol, _, codeVol, _) = validator.ValidateRequest(badVolReq);
        Assert.False(vVol);
        Assert.Equal("ERR_INVALID_VOLUME", codeVol);

        // Out-of-order SFC /scannow without verified DISM RestoreHealth in SQLite MUST fail closed!
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite51_broker_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var dispatcher = new BrokerActionDispatcher(journal);
            var sfcReq = new BrokerRequest(
                BrokerConstants.ProtocolVersion, "repair.sfc.repair",
                "nonce-sfc-order-1234567890", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new Dictionary<string, string> { ["explicitConsent"] = "true" });
            var resp = await dispatcher.DispatchAsync(sfcReq);
            Assert.False(resp.Accepted);
            Assert.True(resp.StatusCode is "BLOCKED_DISM_ORDER" or "BLOCKED_HEAVY_GATE");
        }
        finally
        {
            try { if (File.Exists(dbPath)) File.Delete(dbPath); } catch { }
        }
    }

    [Fact]
    public void AuditRemediation_C03_H01_H02_M01_M06_AllDefeated()
    {
        // H-01: 1-char path and null broker parameter MUST NOT crash with exception
        Assert.False(ClamAvEngineService.ValidateScanTargetPath("a").IsValid);
        Assert.False(QuarantineVaultService.InspectFileIdentity("a", "00", null).Checks.AllPassed);
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "S-1-5-21-0-0-0-1001";
        var validator = new BrokerRequestValidator(sid);
        var nullParamReq = new BrokerRequest(
            BrokerConstants.ProtocolVersion, "storage.component.cleanup",
            "nonce-null-param-1234567890", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
            new Dictionary<string, string> { ["explicitConsent"] = "true", ["bad"] = null! });
        var (vNull, _, codeNull, _) = validator.ValidateRequest(nullParamReq);
        Assert.False(vNull);
        Assert.Equal("ERR_PARAM_VALUE", codeNull);

        // H-02: null authorizedScopeRoot MUST fail closed
        Assert.False(QuarantineVaultService.InspectFileIdentity(Path.GetTempFileName(), "00", authorizedScopeRoot: null).Checks.AuthorizedScope);

        // C-03: Spoofed 0-byte manifest + future-dated CVD DB MUST stay Blocked (negative clock skew!)
        string fakeDir = Path.Combine(Path.GetTempPath(), $"ignite51_c03_{Guid.NewGuid():N}");
        string fakeDb = Path.Combine(fakeDir, "db");
        Directory.CreateDirectory(fakeDb);
        try
        {
            File.WriteAllText(Path.Combine(fakeDir, "clamscan.exe"), "FAKE");
            File.WriteAllText(Path.Combine(fakeDir, "engine_manifest.verified.json"), "{}");
            File.WriteAllText(Path.Combine(fakeDir, "COPYING.txt"), new string('G', 200));
            long futureEpoch = DateTimeOffset.UtcNow.AddHours(24).ToUnixTimeSeconds();
            byte[] cvd = new byte[512];
            Encoding.ASCII.GetBytes($"ClamAV-VDB:19 Dec 2026 04-00 +0000:28000:100000:90:a:b:c:{futureEpoch}", cvd);
            File.WriteAllBytes(Path.Combine(fakeDb, "daily.cvd"), cvd);

            var clam = new ClamAvEngineService(fakeDir, fakeDb);
            var st = clam.InspectEngineStatus();
            Assert.Equal(SecurityEngineCapabilityState.Blocked, st.CapabilityState);
            Assert.False(st.PackageManifestVerified);
            Assert.True(st.DbAgeHours < 0); // Negative clock skew preserved, never clamped to 0!
        }
        finally
        {
            try { if (Directory.Exists(fakeDir)) Directory.Delete(fakeDir, recursive: true); } catch { }
        }

        // M-01: Browser profile & relative path protection
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\Users\Admin\AppData\Local\Google\Chrome\User Data\Default\Cookies"));
        Assert.True(SelectiveCleanupService.IsProtectedPersonalOrSecurityPath(@"C:\pagefile.sys"));

        // M-06: hosts inline "# localhost" hijack bypass defeated
        string tmpHosts = Path.Combine(Path.GetTempPath(), $"ignite51_hosts_{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(tmpHosts, "127.0.0.1 localhost\n1.2.3.4 bank.com # localhost\n");
            Assert.Equal(1, PostInfectionRecoveryService.CountCustomHostsEntries(tmpHosts));
        }
        finally
        {
            try { if (File.Exists(tmpHosts)) File.Delete(tmpHosts); } catch { }
        }
    }
}
