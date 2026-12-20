using System.Text;
using Nexcore.Core.Contracts;
using Nexcore.Core.Navigation;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Unit;

public sealed class Ignite51ContractsAndVaultTests
{
    private static QuarantineIdentityChecks AllIdentityOk =>
        new(true, true, true, true, true, true, true, true, true, true);

    [Theory]
    [InlineData(true, true, true, true, true, 12.0, false, SecurityEngineCapabilityState.Ready)]   // Ready even when Defender is OFF!
    [InlineData(true, true, true, true, true, 48.0, false, SecurityEngineCapabilityState.Ready)]   // Boundary 48h = Ready
    [InlineData(true, true, true, true, true, 48.1, true, SecurityEngineCapabilityState.Limited)]  // > 48h = Limited
    [InlineData(true, true, true, true, false, 1.0, true, SecurityEngineCapabilityState.Blocked)]  // Invalid DB = Blocked
    [InlineData(false, true, true, true, true, 1.0, true, SecurityEngineCapabilityState.Blocked)]  // Unverified pkg = Blocked
    [InlineData(true, false, true, true, true, 1.0, true, SecurityEngineCapabilityState.Blocked)]  // Unapproved license = Blocked
    [InlineData(true, true, true, true, true, -1.0, true, SecurityEngineCapabilityState.Blocked)]  // Negative age = Blocked
    public void EngineCapability_MatchesContracts51_IndependentOfDefender(
        bool pkg, bool lic, bool rid, bool ver, bool dbValid, double dbAge, bool defenderActive,
        SecurityEngineCapabilityState expected)
    {
        var actual = Ignite51Contracts.EvaluateEngineCapability(
            new ClamAvEngineCapabilityInput(pkg, lic, rid, ver, dbValid, dbAge, defenderActive));
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, true, false, true, SecurityScanOutcomeKind.NoDetectionsInScope)]
    [InlineData(1, 2, 0, 0, true, false, true, SecurityScanOutcomeKind.Detections)]
    [InlineData(2, 1, 1, 0, true, false, true, SecurityScanOutcomeKind.Partial)]
    [InlineData(2, 0, 1, 0, true, false, true, SecurityScanOutcomeKind.Inconclusive)]
    [InlineData(0, 0, 0, 3, true, false, true, SecurityScanOutcomeKind.Inconclusive)] // Skips cannot be Clean!
    [InlineData(0, 0, 0, 0, false, false, true, SecurityScanOutcomeKind.Inconclusive)] // Incomplete cannot be Clean!
    [InlineData(0, 0, 0, 0, true, true, true, SecurityScanOutcomeKind.Inconclusive)]   // Truncated cannot be Clean!
    [InlineData(0, 0, 0, 0, true, false, false, SecurityScanOutcomeKind.Inconclusive)] // Uncorrelated cannot be Clean!
    [InlineData(1, 0, 0, 0, true, false, true, SecurityScanOutcomeKind.Inconclusive)]  // Exit 1 with 0 findings = Inconclusive!
    [InlineData(0, 1, 0, 0, true, false, true, SecurityScanOutcomeKind.Inconclusive)]  // Exit 0 with findings = Inconclusive!
    public void ScanClassification_MatchesContracts51_Faithfully(
        int exitCode, int findings, int errors, int skipped, bool completed, bool truncated, bool correlated,
        SecurityScanOutcomeKind expected)
    {
        var actual = Ignite51Contracts.ClassifyScanStatus(
            new ScanClassificationInput(exitCode, findings, errors, skipped, completed, truncated, correlated));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void QuarantineGate_BlocksStaleDbAndMissingIdentityBits()
    {
        Assert.True(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, true, true, AllIdentityOk));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Limited, true, true, AllIdentityOk));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Blocked, true, true, AllIdentityOk));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, false, true, AllIdentityOk));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, true, false, AllIdentityOk));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, true, true, AllIdentityOk with { NoHardlink = false }));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, true, true, AllIdentityOk with { NoReparse = false }));
        Assert.False(Ignite51Contracts.EvaluateQuarantineGate(SecurityEngineCapabilityState.Ready, true, true, AllIdentityOk with { NoAds = false }));
    }

    [Fact]
    public void HeavyMaintenanceAndRepairOrderAndPackageGates_FailClosed()
    {
        Assert.True(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(true, true, false, false, false, false)));
        Assert.False(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(false, true, false, false, false, false)));
        Assert.False(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(true, true, true, false, false, false)));
        Assert.False(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(true, true, false, true, false, false)));
        Assert.False(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(true, true, false, false, true, false)));
        Assert.False(Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(true, true, false, false, false, true)));

        Assert.Equal("sfc", Ignite51Contracts.EvaluateRepairNextStep(dismVerified: true, sfcEligible: true));
        Assert.Equal("blocked", Ignite51Contracts.EvaluateRepairNextStep(dismVerified: false, sfcEligible: true));
        Assert.Equal("blocked", Ignite51Contracts.EvaluateRepairNextStep(dismVerified: true, sfcEligible: false));

        var fullPkg = new EnginePackageGateInput(true, true, true, true, true, true, true, true);
        Assert.True(Ignite51Contracts.EvaluateEnginePackageGate(fullPkg));
        Assert.False(Ignite51Contracts.EvaluateEnginePackageGate(fullPkg with { LicenseApproval = false }));
        Assert.False(Ignite51Contracts.EvaluateEnginePackageGate(fullPkg with { PinnedDigest = false }));
    }

    [Fact]
    public void ClamAv_Cvd512HeaderParser_ParsesOfficialFormat()
    {
        long epoch = DateTimeOffset.UtcNow.AddHours(-6).ToUnixTimeSeconds();
        string raw = $"ClamAV-VDB:18 Dec 2026 04-00 +0000:27512:2084123:90:abcd1234:sigxyz:raynman:{epoch}";
        byte[] buf = new byte[512];
        Encoding.ASCII.GetBytes(raw, buf);

        var parsed = ClamAvEngineService.ParseCvdHeader(buf, "daily.cvd");
        Assert.NotNull(parsed);
        Assert.Equal(27512, parsed.Version);
        Assert.Equal(2084123, parsed.SignatureCount);
        Assert.Equal("raynman", parsed.Builder);
        Assert.NotNull(parsed.BuildTimeUtc);

        Assert.Null(ClamAvEngineService.ParseCvdHeader(Encoding.ASCII.GetBytes("INVALID-HEADER"), "bad.cvd"));
    }

    [Fact]
    public void ClamAv_ScanOutputParser_ClassifiesCleanDetectionsAndPartialAccurately()
    {
        var now = DateTimeOffset.UtcNow;

        var cleanOut = new ClamProcessResult(0,
            "----------- SCAN SUMMARY -----------\nKnown viruses: 8600000\nScanned files: 42\nInfected files: 0\nTotal errors: 0\n",
            string.Empty, false, false);
        var cleanReport = ClamAvEngineService.ParseClamScanOutput("scan-1", "Áreas prioritárias", "C:\\Temp", cleanOut, 0, "1.4.2", "daily v27512", false, now, now);
        Assert.Equal(SecurityScanOutcomeKind.NoDetectionsInScope, cleanReport.Outcome);
        Assert.Equal(42, cleanReport.ScannedFiles);

        var detectOut = new ClamProcessResult(1,
            "C:\\Temp\\sample.bin: Win.Test.EICAR_HDB-1 FOUND\n----------- SCAN SUMMARY -----------\nScanned files: 10\nInfected files: 1\n",
            string.Empty, false, false);
        var detectReport = ClamAvEngineService.ParseClamScanOutput("scan-2", "Pasta escolhida", "C:\\Temp", detectOut, 0, "1.4.2", "daily v27512", false, now, now);
        Assert.Equal(SecurityScanOutcomeKind.Detections, detectReport.Outcome);
        Assert.Single(detectReport.Findings);
        Assert.Equal("Win.Test.EICAR_HDB-1", detectReport.Findings[0].DetectionName);

        var partialOut = new ClamProcessResult(2,
            "C:\\Temp\\sample.bin: Test.Sig FOUND\nC:\\Temp\\locked.bin: Permission denied\n----------- SCAN SUMMARY -----------\nScanned files: 10\nInfected files: 1\nTotal errors: 1\n",
            string.Empty, false, false);
        var partialReport = ClamAvEngineService.ParseClamScanOutput("scan-3", "Pasta", "C:\\Temp", partialOut, 0, "1.4.2", "daily v27512", false, now, now);
        Assert.Equal(SecurityScanOutcomeKind.Partial, partialReport.Outcome);

        var truncatedOut = new ClamProcessResult(0, "C:\\Temp\\ok.txt: OK\n", string.Empty, false, false);
        var truncReport = ClamAvEngineService.ParseClamScanOutput("scan-4", "Pasta", "C:\\Temp", truncatedOut, 0, "1.4.2", "daily v27512", false, now, now);
        Assert.Equal(SecurityScanOutcomeKind.Inconclusive, truncReport.Outcome);
    }

    [Fact]
    public void NavigationRegistry_Ignite51_Has10PrimaryAreasAndHealthModules()
    {
        Assert.Equal(11, NavigationRegistry.PrimaryAreas.Count);
        var healthArea = NavigationRegistry.PrimaryAreas.Single(a => a.Id == "health");
        Assert.Equal("Saúde do PC", healthArea.Title);
        Assert.Equal("IconShieldCheck", healthArea.IconKey);
        Assert.Equal("MANUTENÇÃO", healthArea.SidebarRegion);
        Assert.Equal(5, NavigationRegistry.GetScreensForArea("health").Count);

        var searchHits = NavigationRegistry.Search("clamav");
        Assert.Contains(searchHits, s => s.Id == "F27");
        Assert.Contains(NavigationRegistry.Search("ssd"), s => s.Id == "F29");
    }

    [Fact]
    public void WindowsRepair_MultilingualInterpreter_HandlesPtBrAndEnglishAndReboot()
    {
        var now = DateTimeOffset.UtcNow;
        var ptCorrupt = WindowsRepairService.InterpretOutput(
            "repair.sfc.verify", "SFC /verifyonly", true,
            new RepairProcessResult(0, "A Proteção de Recursos do Windows encontrou arquivos corrompidos.", "", false),
            new CbsCorrelationResult(false, 0, "CBS ok"), now, now);
        Assert.True(ptCorrupt.IntegrityIssuesDetected);

        var cbsUnrepairable = WindowsRepairService.InterpretOutput(
            "repair.sfc.repair", "SFC /scannow", false,
            new RepairProcessResult(0, "Finished", "", false),
            new CbsCorrelationResult(true, 2, "CBS [SR] registrou itens não reparáveis"), now, now);
        Assert.Equal(MaintenanceJobState.Partial, cbsUnrepairable.State);
        Assert.False(cbsUnrepairable.RepairVerified);

        var enReboot = WindowsRepairService.InterpretOutput(
            "repair.dism.restore", "DISM RestoreHealth", false,
            new RepairProcessResult(3010, "The restore operation completed successfully. A reboot is required.", "", false),
            new CbsCorrelationResult(false, 0, "CBS ok"), now, now);
        Assert.Equal(MaintenanceJobState.AwaitingReboot, enReboot.State);
        Assert.True(enReboot.RebootRecommended);
        Assert.False(enReboot.RepairVerified); // H-04: AwaitingReboot MUST NOT unlock SFC!

        var noReboot = WindowsRepairService.InterpretOutput(
            "repair.dism.restore", "DISM RestoreHealth", false,
            new RepairProcessResult(0, "The operation completed successfully. No reboot required.", "", false),
            new CbsCorrelationResult(false, 0, "CBS ok"), now, now);
        Assert.False(noReboot.RebootRecommended);
        Assert.True(noReboot.RepairVerified);

        var uacBlocked = WindowsRepairService.InterpretOutput(
            "repair.dism.check", "DISM CheckHealth", true,
            new RepairProcessResult(740, "Error: 740 Elevated permissions are required.", "", false),
            new CbsCorrelationResult(false, 0, "CBS ok"), now, now);
        Assert.Equal(MaintenanceJobState.Blocked, uacBlocked.State);
    }
}
