using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Security;

public sealed class Ignite60AdversarialSecurityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    private const string TestSid = "S-1-5-21-1000-2000-3000-1001";

    [Fact]
    public void AdminBroker60_AllowlistHas36Ops_AndHardRejectsSvcHostWrite()
    {
        Assert.Equal(36, BrokerConstants.AllowlistedOperations.Count);
        Assert.DoesNotContain("system.svchost.write", BrokerConstants.AllowlistedOperations);
        Assert.DoesNotContain("system.svchost.split", BrokerConstants.AllowlistedOperations);

        var validator = new BrokerRequestValidator(TestSid);
        var req = new BrokerRequest(
            ProtocolVersion: 1,
            OperationId: "system.svchost.write",
            Nonce: "nonce-svchost-attack-0001",
            CorrelationId: Guid.NewGuid(),
            IssuedUtc: FixedNow,
            CallerSid: TestSid,
            DryRun: false,
            Parameters: new Dictionary<string, string>
            {
                ["explicitConsent"] = "true",
                ["value"] = "67108864"
            });

        var (valid, _, code, _) = validator.ValidateRequest(req, FixedNow);
        Assert.False(valid);
        Assert.Equal("ERR_NOT_ALLOWLISTED", code);
    }

    [Theory]
    [InlineData("WinDefend")]
    [InlineData("SecurityHealthService")]
    [InlineData("wuauserv")]
    [InlineData("DiagTrack")]
    [InlineData("vgc")]
    [InlineData("InstallService")]
    [InlineData("EventLog")]
    [InlineData("RpcSs")]
    [InlineData("SharedAccess")]
    [InlineData("WbioSrvc")]
    [InlineData("wisvc")]
    public async Task AdminBroker60_RejectsProtectedServices_OnBothManualAndDisableOps(string protectedService)
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite60_brk_prot_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var dispatcher = new BrokerActionDispatcher(journal);
            foreach (string op in new[] { "service.optional.native.manual", "service.optional.native.disable" })
            {
                var req = new BrokerRequest(
                    ProtocolVersion: 1,
                    OperationId: op,
                    Nonce: $"nonce-prot-{protectedService}-{Guid.NewGuid():N}"[..32],
                    CorrelationId: Guid.NewGuid(),
                    IssuedUtc: FixedNow,
                    CallerSid: TestSid,
                    DryRun: false,
                    Parameters: new Dictionary<string, string>
                    {
                        ["explicitConsent"] = "true",
                        ["r2Consent"] = "true",
                        ["serviceName"] = protectedService
                    });

                var res = await dispatcher.DispatchAsync(req);
                Assert.False(res.Accepted);
            }
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public async Task AdminBroker60_RequiresExplicitConsent_ForServiceDisable_AndHibernateToggle()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite60_brk_cons_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var dispatcher = new BrokerActionDispatcher(journal);

            var noConsentDisable = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "service.optional.native.disable",
                Nonce: "nonce-noconsent-svc-0001",
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: FixedNow,
                CallerSid: TestSid,
                DryRun: false,
                Parameters: new Dictionary<string, string> { ["serviceName"] = "Fax" });

            var res1 = await dispatcher.DispatchAsync(noConsentDisable);
            Assert.False(res1.Accepted);
            Assert.Equal("ERR_CONSENT_REQUIRED", res1.StatusCode);

            var noConsentHiber = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "system.hibernate.disable",
                Nonce: "nonce-noconsent-hib-0001",
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: FixedNow,
                CallerSid: TestSid,
                DryRun: false,
                Parameters: new Dictionary<string, string>());

            var res2 = await dispatcher.DispatchAsync(noConsentHiber);
            Assert.False(res2.Accepted);
            Assert.Equal("ERR_CONSENT_REQUIRED", res2.StatusCode);

            // P0-1 regression: service.optional.native.manual cannot mutate R2 Disabled service (RetailDemo)
            var mismatchOp = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "service.optional.native.manual",
                Nonce: "nonce-mismatch-op-0001",
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: FixedNow,
                CallerSid: TestSid,
                DryRun: false,
                Parameters: new Dictionary<string, string>
                {
                    ["explicitConsent"] = "true",
                    ["serviceName"] = "RetailDemo"
                });
            var resMismatch = await dispatcher.DispatchAsync(mismatchOp);
            Assert.False(resMismatch.Accepted);
            Assert.Equal("BLOCKED_OPERATION_MISMATCH", resMismatch.StatusCode);

            // P0-3 regression: system.hibernate.disable with generic explicitConsent ONLY (no explicitR2Consent) MUST fail!
            var genericOnlyHiber = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "system.hibernate.disable",
                Nonce: "nonce-hiber-nor2-0001",
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: FixedNow,
                CallerSid: TestSid,
                DryRun: false,
                Parameters: new Dictionary<string, string> { ["explicitConsent"] = "true" });
            var resNoR2 = await dispatcher.DispatchAsync(genericOnlyHiber);
            Assert.False(resNoR2.Accepted);
            Assert.Equal("ERR_R2_CONSENT_REQUIRED", resNoR2.StatusCode);

            // P0-3 regression: power.profile.boost.factory with frequencyRequest MUST be rejected by validator & dispatcher!
            var validator = new BrokerRequestValidator(TestSid);
            var fixedFreqReq = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "power.profile.boost.factory",
                Nonce: "nonce-fixed-freq-0001",
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: FixedNow,
                CallerSid: TestSid,
                DryRun: false,
                Parameters: new Dictionary<string, string>
                {
                    ["explicitConsent"] = "true",
                    ["frequencyRequest"] = "4.5"
                });
            var (freqValid, _, freqCode, _) = validator.ValidateRequest(fixedFreqReq, FixedNow);
            Assert.False(freqValid);
            Assert.Equal("BLOCKED_FIXED_FREQ_OVERRIDE", freqCode);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void IndependentDriverCatalog_DefaultScan_ZeroWuaInvocations_AndReadsConfig()
    {
        string repoRoot = FindRepoRoot();
        var cfg = IndependentDriverCatalogService.LoadDriverFeedConfigFromAppDirectory(repoRoot);
        Assert.True(cfg.Configured);
        Assert.NotNull(cfg.ManifestUrl);
        Assert.StartsWith("https://github.com/bielzzintm-rgb/IGNITE/", cfg.ManifestUrl!, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(cfg.DedicatedPublicKeyPem));

        // Ensure driver catalog dedicated public key is strictly distinct from app updater public key!
        var appUpdCfg = AppUpdaterService.LoadChannelConfigFromAppDirectory(repoRoot);
        Assert.NotEqual(appUpdCfg.PinnedManifestKey, cfg.DedicatedPublicKeyPem);

        // Unconfigured config MUST still fail closed with catalog_unavailable and 0 WUA calls!
        var uncfgSvc = new IndependentDriverCatalogService(DriverFeedConfig.DefaultUnconfigured);
        var uncfgScan = uncfgSvc.RunDefaultIndependentScan(presentDevices: []);
        Assert.Equal(0, uncfgScan.WuaInvocationsDuringScan);
        Assert.Equal(0, uncfgSvc.WuaInvocationCount);
        Assert.False(uncfgScan.CatalogConfigured);
        Assert.Equal("catalog_unavailable", uncfgScan.ProviderUsed);
    }

    [Fact]
    public void SystemEnergyAndHostService_SvcHostInspect_IsReadOnly_AndObservesRealLiveHost()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite60_svchost_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var svc = new SystemEnergyAndHostService(journal);

            var snap = svc.InspectSvcHostGrouping();
            Assert.False(snap.WriteAllowedInProduction);
            Assert.True(snap.LiveSvcHostCount > 0, "Expected real live svchost.exe count > 0 on Windows host");
            Assert.True(snap.PhysicalRamKb > 0, "Expected real physical RAM > 0 KB");
            Assert.False(string.IsNullOrWhiteSpace(snap.SimpleExplanation));

            var hiber = svc.InspectHibernation();
            Assert.False(string.IsNullOrWhiteSpace(hiber.SimpleStatusLabel));
            Assert.False(string.IsNullOrWhiteSpace(hiber.ConsequencesWarning));

            // Writing hibernation without homologation must fail closed
            var blocked = svc.SetHibernationElevated(enable: false, explicitR2Consent: true, noGameOrLiveActive: true, homologatedOverride: false);
            Assert.False(blocked.Succeeded);
            Assert.Equal(ActionLifecycleState.Blocked, blocked.LifecycleState);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void AppUpdater60_DefaultBuild600Seq4_Rejects550And600_Accepts610Seq5()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite60_upd_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var policy = UpdatePolicyConfig.DefaultUnconfigured with
            {
                Configured = true,
                FeedUrl = "https://github.com/ignite/releases/latest/download/manifest.json",
                PinnedManifestKey = pubPem
            };
            using var updater = new AppUpdaterService(journal, policy);
            Assert.Equal("6.0.2", updater.CurrentBuild.Version);
            Assert.Equal(6, updater.CurrentBuild.Sequence);

            byte[] SignManifest(string version, int sequence, out string sigB64)
            {
                var obj = new
                {
                    schema = 1,
                    version,
                    sequence,
                    channel = "stable",
                    rid = "win-x64",
                    min_os_build = 19044,
                    issued_utc = "2026-12-01T00:00:00Z",
                    expires_utc = "2027-01-31T00:00:00Z",
                    asset_name = "IGNITE_Setup_x64.exe",
                    asset_url = $"https://github.com/ignite/releases/download/v{version}/IGNITE_Setup_x64.exe",
                    asset_size = 2048L,
                    asset_sha256 = new string('b', 64),
                    publisher_policy = "CN=IGNITE Project",
                    example_only = false
                };
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj));
                sigB64 = Convert.ToBase64String(ecdsa.SignData(bytes, HashAlgorithmName.SHA256));
                return bytes;
            }

            byte[] m55 = SignManifest("5.5.0", 3, out string s55);
            Assert.Equal("VERSION_NOT_NEWER", updater.EvaluateDownloadedManifestBytes(m55, s55, FixedNow).ReasonCode);

            byte[] m601Old = SignManifest("6.0.1", 5, out string s601Old);
            Assert.Equal("VERSION_NOT_NEWER", updater.EvaluateDownloadedManifestBytes(m601Old, s601Old, FixedNow).ReasonCode);

            byte[] m60Same = SignManifest("6.0.2", 6, out string s60Same);
            var sameRes = updater.EvaluateDownloadedManifestBytes(m60Same, s60Same, FixedNow);
            Assert.False(sameRes.UpdateAvailable);
            Assert.Equal("UP_TO_DATE", sameRes.ReasonCode);

            byte[] m61Replay = SignManifest("6.1.0", 6, out string s61Replay);
            Assert.Equal("SEQUENCE_REPLAY", updater.EvaluateDownloadedManifestBytes(m61Replay, s61Replay, FixedNow).ReasonCode);

            byte[] m61Valid = SignManifest("6.1.0", 7, out string s61Valid);
            var okRes = updater.EvaluateDownloadedManifestBytes(m61Valid, s61Valid, FixedNow);
            Assert.True(okRes.UpdateAvailable);
            Assert.Equal("UPDATE_AVAILABLE", okRes.ReasonCode);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Nexcore.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate Nexcore.sln above test output directory.");
    }
}
