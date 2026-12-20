using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Security;

public sealed class Ignite55AdversarialSecurityTests
{
    private const string TestSid = "S-1-5-21-1000-2000-3000-1001";

    [Theory]
    [InlineData("tuning.official.handoff")]
    [InlineData("drivers.open.official")]
    [InlineData("shell.exec")]
    public void BrokerValidator_RejectsRetiredHandoffsAndUnknownOperations(string opId)
    {
        var validator = new BrokerRequestValidator(TestSid);
        var req = new BrokerRequest(
            BrokerConstants.ProtocolVersion,
            opId,
            "nonce_1234567890abcdef",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            TestSid,
            DryRun: false,
            new Dictionary<string, string> { ["explicitConsent"] = "true" });

        var (valid, _, code, _) = validator.ValidateRequest(req);
        Assert.False(valid);
        Assert.Equal("ERR_NOT_ALLOWLISTED", code);
    }

    [Theory]
    [InlineData("wuauserv")]
    [InlineData("WinDefend")]
    [InlineData("mpssvc")]
    [InlineData("DiagTrack")]
    [InlineData("vgc")]
    [InlineData("RpcSs")]
    [InlineData("Dnscache")]
    public async Task BrokerDispatcher_And_OptionalServicesDebloat_BlockProtectedServices(string protectedService)
    {
        Assert.True(OptionalServicesDebloatService.IsProtectedService(protectedService));
        Assert.False(OptionalServicesDebloatService.ChangeServiceStartTypeNative(protectedService, OptionalServicesDebloatService.ServiceDisabled, out _));

        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite55_sec_svc_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var dispatcher = new BrokerActionDispatcher(journal);
            var req = new BrokerRequest(
                1, "debloat.services.apply", "nonce_svc_1234567890", Guid.NewGuid(),
                DateTimeOffset.UtcNow, TestSid, false,
                new Dictionary<string, string>
                {
                    ["explicitConsent"] = "true",
                    ["serviceName"] = protectedService
                });

            var resp = await dispatcher.DispatchAsync(req);
            Assert.False(resp.Accepted);
            Assert.Equal("BLOCKED_PROTECTED_SERVICE", resp.StatusCode);
        }
        finally
        {
            TryDeleteDb(dbPath);
        }
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("169.254.1.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("ff02::1")]
    [InlineData("1.1.1.1/24")]
    [InlineData("1.1.1.1%1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:0.0.0.0")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("1.1")]
    [InlineData("167772161")]
    public void CustomDnsIpValidator_BlocksUnsafeRangesAndSyntax(string badIp)
    {
        Assert.False(Ignite55Contracts.IsValidCustomDnsIp(badIp, out _, out _));
    }

    [Fact]
    public void AuditRemediation_BrokerDryRunAndCallerBooleansAndInfCatalogBinding_FailClosed()
    {
        var validator = new BrokerRequestValidator(TestSid);

        // P0-2: DryRun MUST still reject protected service and invalid DNS IP at validator boundary!
        var dryProtected = new BrokerRequest(1, "debloat.services.apply", "nonce_dry_prot_123456", Guid.NewGuid(),
            DateTimeOffset.UtcNow, TestSid, DryRun: true, new Dictionary<string, string> { ["serviceName"] = "WinDefend" });
        Assert.False(validator.ValidateRequest(dryProtected).Valid);

        var dryBadDns = new BrokerRequest(1, "network.dns.apply", "nonce_dry_dns_123456", Guid.NewGuid(),
            DateTimeOffset.UtcNow, TestSid, DryRun: true, new Dictionary<string, string> { ["adapterGuid"] = Guid.NewGuid().ToString("D"), ["servers"] = ",,," });
        Assert.False(validator.ValidateRequest(dryBadDns).Valid);

        // P0-1: Fake INF referencing a non-.cat signed binary or using pre-[Version] Class bypass MUST fail closed!
        string tmpDir = Path.Combine(Path.GetTempPath(), $"ignite55_inf_audit_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            string fakeInf = Path.Combine(tmpDir, "spoof.inf");
            File.WriteAllText(fakeInf, "Class=Net\n[Version]\nClass=%Crit%\nClassGuid={4D36E97D-E325-11CE-BFC1-08002BE10318}\nCatalogFile=fake.cat\n[Strings]\nCrit=\"System\"\n");
            File.WriteAllBytes(Path.Combine(tmpDir, "fake.cat"), [0x01, 0x02, 0x03]);
            var insp = new IndependentDriverCatalogService().InspectLocalInfPackage(fakeInf, []);
            Assert.False(insp.IsValidForReview);
            Assert.True(insp.IsCriticalClassBlocked);
            Assert.False(insp.CatalogTrustVerified);
        }
        finally
        {
            try { Directory.Delete(tmpDir, true); } catch { }
        }

        // P2-1: Canonical System32 check rejects spoofed binary paths containing "svchost.exe" outside System32
        Assert.False(OptionalServicesDebloatService.IsCanonicalSystem32Binary(@"C:\Temp\svchost.exe -k netsvcs"));
        Assert.True(OptionalServicesDebloatService.IsCanonicalSystem32Binary(@"%SystemRoot%\System32\svchost.exe -k netsvcs"));
    }

    [Fact]
    public void IndependentDriverCatalog_RejectsTamperedExpiredRevokedOrReplayManifests()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();
        var cfg = new DriverFeedConfig(true, "https://drivers.example/manifest.json", pubPem, ["drivers.example"], LastAcceptedSequence: 10);
        var svc = new IndependentDriverCatalogService(cfg);

        // Valid signed manifest (seq 11, future expiry)
        byte[] goodPayload = Encoding.UTF8.GetBytes("""{"configured":true,"sequence":11,"revoked":false,"expires_utc":"2030-01-01T00:00:00Z"}""");
        byte[] goodSig = ecdsa.SignData(goodPayload, HashAlgorithmName.SHA256);
        var (ok, _, seq) = svc.VerifySignedCatalogManifest(goodPayload, goodSig);
        Assert.True(ok);
        Assert.Equal(11, seq);

        // Tampered payload rejected
        byte[] tampered = Encoding.UTF8.GetBytes("""{"configured":true,"sequence":12,"revoked":false,"expires_utc":"2030-01-01T00:00:00Z"}""");
        Assert.False(svc.VerifySignedCatalogManifest(tampered, goodSig).Valid);

        // Replay sequence (<= 10) rejected even with valid signature
        byte[] replay = Encoding.UTF8.GetBytes("""{"configured":true,"sequence":10,"revoked":false,"expires_utc":"2030-01-01T00:00:00Z"}""");
        Assert.False(svc.VerifySignedCatalogManifest(replay, ecdsa.SignData(replay, HashAlgorithmName.SHA256)).Valid);

        // Expired manifest rejected
        byte[] expired = Encoding.UTF8.GetBytes("""{"configured":true,"sequence":12,"revoked":false,"expires_utc":"2020-01-01T00:00:00Z"}""");
        Assert.False(svc.VerifySignedCatalogManifest(expired, ecdsa.SignData(expired, HashAlgorithmName.SHA256)).Valid);

        // Revoked manifest rejected
        byte[] revoked = Encoding.UTF8.GetBytes("""{"configured":true,"sequence":12,"revoked":true,"expires_utc":"2030-01-01T00:00:00Z"}""");
        Assert.False(svc.VerifySignedCatalogManifest(revoked, ecdsa.SignData(revoked, HashAlgorithmName.SHA256)).Valid);
    }

    [Fact]
    public void LocalDriverImport_And_GameLibrary_RejectUnsafeFilesAndPaths()
    {
        var drv = new IndependentDriverCatalogService();
        // Reject UNC, traversal, ADS, non-.inf EXE
        Assert.False(drv.InspectLocalInfPackage(@"\\evil\share\driver.inf", []).IsValidForReview);
        Assert.False(drv.InspectLocalInfPackage(@"C:\temp\..\windows\driver.inf", []).IsValidForReview);
        Assert.False(drv.InspectLocalInfPackage(@"C:\temp\driver.inf:ads", []).IsValidForReview);
        Assert.False(drv.InspectLocalInfPackage(@"C:\Windows\System32\cmd.exe", []).IsValidForReview);

        // Game library rejects Windows binaries, launchers, anti-cheat, UNC paths
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite55_sec_game_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(dbPath);
            var gl = new GameLibraryService(journal);
            Assert.False(gl.ValidateAndRegisterManualExecutable(@"C:\Windows\System32\cmd.exe").Valid);
            Assert.False(gl.ValidateAndRegisterManualExecutable(@"\\server\share\game.exe").Valid);
            Assert.False(gl.ValidateAndRegisterManualExecutable(@"C:\Games\vgc.exe").Valid);
        }
        finally
        {
            TryDeleteDb(dbPath);
        }
    }

    [Fact]
    public void RecoveryJournalStore_DetectsTamperingIn55Tables()
    {
        string dbPath = Path.Combine(Path.GetTempPath(), $"ignite55_tamper_{Guid.NewGuid():N}.db");
        try
        {
            using var store = new RecoveryJournalStore(dbPath);
            store.UpsertDnsChangeRecord(DnsChangeRecord.Create(
                Guid.NewGuid().ToString("D"), "Ethernet", "IPv4", true, "192.168.1.1", "", "1.1.1.1", "cloudflare_standard", "Verified"));
            Assert.True(store.CheckIntegrity().IsHealthy);

            // Tamper directly with SQLite dns_change_history row
            using (var conn = new SqliteConnection($"Data Source={dbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "UPDATE dns_change_history SET applied_servers = '6.6.6.6';";
                cmd.ExecuteNonQuery();
            }

            var report = store.CheckIntegrity();
            Assert.False(report.IsHealthy);
            Assert.Contains("dns=1", report.ErrorMessage);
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
