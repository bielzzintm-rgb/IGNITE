using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.AdminBroker;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Security;

/// <summary>
/// Adversarial security test suite for IGNITE 4.0 surfaces:
/// - F25 AppUpdaterService (tampered manifest, forged sig, expired, downgrade, replay, wrong RID,
///   disallowed host, hash mismatch, unsigned Authenticode WinVerifyTrust rejection, game/live active, unconfigured channel).
/// - AdminBroker BrokerActionDispatcher (missing consent, sandbox escape subkey, unapproved driver/update gates).
/// - TuningCenterService (CPU OC/UV, boot, one-click, firmware hard blocks).
/// </summary>
public sealed class Ignite40AdversarialSecurityTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AppUpdater_UnconfiguredChannel_ReturnsCleanChannelNotConfigured()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_upd_unconf_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            using var updater = new AppUpdaterService(journal, UpdatePolicyConfig.DefaultUnconfigured);
            var res = await updater.CheckForUpdatesAsync(FixedNow);

            Assert.False(res.ChannelConfigured);
            Assert.False(res.UpdateAvailable);
            Assert.Equal("CHANNEL_NOT_CONFIGURED", res.ReasonCode);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void AppUpdater_ManifestGate_RejectsAllAdversarialCases_AndAcceptsValidSignedManifest()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_upd_adv_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var policy = UpdatePolicyConfig.DefaultUnconfigured with
            {
                Configured = true,
                FeedUrl = "https://github.com/ignite/releases/latest/download/manifest.json",
                PinnedManifestKey = pubPem
            };
            var current = new CurrentAppBuildInfo("4.0.0", 1, "stable", "win-x64", 26100, "CN=IGNITE");
            using var updater = new AppUpdaterService(journal, policy, current);

            byte[] BuildSigned(object manifestObj, out string sigB64)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifestObj));
                sigB64 = Convert.ToBase64String(ecdsa.SignData(bytes, HashAlgorithmName.SHA256));
                return bytes;
            }

            string goodSha = new('a', 64);
            object ValidObj(
                string version = "4.1.0",
                int sequence = 2,
                string channel = "stable",
                string rid = "win-x64",
                int minOs = 19045,
                string issued = "2026-12-01T00:00:00Z",
                string expires = "2027-01-01T00:00:00Z",
                string assetUrl = "https://github.com/ignite/releases/download/v4.1.0/IGNITE_Setup_x64.exe",
                string assetName = "IGNITE_Setup_x64.exe",
                string pubPolicy = "CN=IGNITE",
                bool exampleOnly = false) => new
                {
                    schema = 1,
                    version,
                    sequence,
                    channel,
                    rid,
                    min_os_build = minOs,
                    issued_utc = issued,
                    expires_utc = expires,
                    asset_name = assetName,
                    asset_url = assetUrl,
                    asset_size = 1024L,
                    asset_sha256 = goodSha,
                    publisher_policy = pubPolicy,
                    example_only = exampleOnly
                };

            // 1. Valid signed manifest -> ACCEPTED
            byte[] validBytes = BuildSigned(ValidObj(), out string validSig);
            var okRes = updater.EvaluateDownloadedManifestBytes(validBytes, validSig, FixedNow);
            Assert.True(okRes.UpdateAvailable);
            Assert.Equal("UPDATE_AVAILABLE", okRes.ReasonCode);

            // 2. Tampered 1 byte after signing -> REJECTED
            byte[] tampered = (byte[])validBytes.Clone();
            tampered[5] ^= 0x01;
            Assert.Equal("BAD_DETACHED_SIGNATURE", updater.EvaluateDownloadedManifestBytes(tampered, validSig, FixedNow).ReasonCode);

            // 3. Forged signature -> REJECTED
            Assert.Equal("BAD_DETACHED_SIGNATURE", updater.EvaluateDownloadedManifestBytes(validBytes, Convert.ToBase64String(new byte[64]), FixedNow).ReasonCode);

            // 4. Expired manifest -> REJECTED
            byte[] expBytes = BuildSigned(ValidObj(expires: "2026-12-10T00:00:00Z"), out string expSig);
            Assert.Equal("MANIFEST_EXPIRED_OR_FUTURE", updater.EvaluateDownloadedManifestBytes(expBytes, expSig, FixedNow).ReasonCode);

            // 5. Downgrade attempt (3.9.9) -> REJECTED
            byte[] downBytes = BuildSigned(ValidObj(version: "3.9.9"), out string downSig);
            Assert.Equal("VERSION_NOT_NEWER", updater.EvaluateDownloadedManifestBytes(downBytes, downSig, FixedNow).ReasonCode);

            // 6. Replay sequence (seq 1 <= current 1) -> REJECTED
            byte[] repBytes = BuildSigned(ValidObj(sequence: 1), out string repSig);
            Assert.Equal("SEQUENCE_REPLAY", updater.EvaluateDownloadedManifestBytes(repBytes, repSig, FixedNow).ReasonCode);

            // 7. Wrong RID -> REJECTED
            byte[] ridBytes = BuildSigned(ValidObj(rid: "win-arm64"), out string ridSig);
            Assert.Equal("RID_MISMATCH", updater.EvaluateDownloadedManifestBytes(ridBytes, ridSig, FixedNow).ReasonCode);

            // 8. Disallowed host -> REJECTED
            byte[] hostBytes = BuildSigned(ValidObj(assetUrl: "https://evil.example.com/IGNITE_Setup_x64.exe"), out string hostSig);
            Assert.Equal("DISALLOWED_ASSET_URL", updater.EvaluateDownloadedManifestBytes(hostBytes, hostSig, FixedNow).ReasonCode);

            // 9. Publisher policy mismatch -> REJECTED
            byte[] pubBytes = BuildSigned(ValidObj(pubPolicy: "CN=Attacker"), out string pubSig);
            Assert.Equal("PUBLISHER_POLICY_MISMATCH", updater.EvaluateDownloadedManifestBytes(pubBytes, pubSig, FixedNow).ReasonCode);

            // 10. Example-only manifest -> REJECTED
            byte[] exBytes = BuildSigned(ValidObj(exampleOnly: true), out string exSig);
            Assert.Equal("INVALID_SCHEMA_OR_EXAMPLE", updater.EvaluateDownloadedManifestBytes(exBytes, exSig, FixedNow).ReasonCode);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public async Task AppUpdater_LocalLoopbackDownload_VerifiesHashBackupAndRejectsUnsignedAuthenticode()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ignite40_upd_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string tempDb = Path.Combine(tempRoot, "journal.db");
        string stagingDir = Path.Combine(tempRoot, "staging");

        int port = 49152 + Random.Shared.Next(1000, 12000);
        string prefix = $"http://127.0.0.1:{port}/";
        byte[] fakeInstallerBytes = Encoding.UTF8.GetBytes("IGNITE_UNSIGNED_TEST_BINARY_PAYLOAD_" + Guid.NewGuid());
        string exactSha = Convert.ToHexString(SHA256.HashData(fakeInstallerBytes)).ToLowerInvariant();

        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();

        var serverTask = Task.Run(async () =>
        {
            for (int i = 0; i < 3; i++)
            {
                var ctx = await listener.GetContextAsync();
                byte[] body = ctx.Request.Url!.AbsolutePath.Contains("corrupt")
                    ? Encoding.UTF8.GetBytes("CORRUPTED_PAYLOAD")
                    : fakeInstallerBytes;
                ctx.Response.ContentLength64 = body.Length;
                await ctx.Response.OutputStream.WriteAsync(body);
                ctx.Response.Close();
            }
        });

        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            using var updater = new AppUpdaterService(journal, UpdatePolicyConfig.DefaultUnconfigured,
                stagingRoot: stagingDir, allowLoopbackHttpForTesting: true);

            var validManifest = new UpdateManifestV1(
                1, "6.1.0", updater.CurrentBuild.Sequence + 1, "stable", "win-x64", 19045,
                "2026-12-01T00:00:00Z", "2027-01-01T00:00:00Z",
                "IGNITE_Setup_x64.exe", $"{prefix}IGNITE_Setup_x64.exe",
                fakeInstallerBytes.Length, exactSha, "CN=IGNITE");

            // 1. Active game/live MUST block download
            var gameBlocked = await updater.DownloadAndVerifyStageAsync(validManifest, explicitUserConsent: true, noGameOrLiveActive: false);
            Assert.Equal("GAME_OR_LIVE_ACTIVE", gameBlocked.ReasonCode);

            // 1b. C-02 regression: path traversal inside Version MUST be blocked fail-closed!
            var traversalManifest = validManifest with { Version = @"6.1.0\..\..\evil" };
            var travBlocked = await updater.DownloadAndVerifyStageAsync(traversalManifest, explicitUserConsent: true, noGameOrLiveActive: true);
            Assert.False(travBlocked.Succeeded);
            Assert.Equal("INVALID_OR_DOWNGRADE_MANIFEST", travBlocked.ReasonCode);

            // 2. Corrupted download (hash mismatch) MUST fail and clean up
            var corruptManifest = validManifest with { AssetUrl = $"{prefix}corrupt" };
            var hashFail = await updater.DownloadAndVerifyStageInternalAsync(corruptManifest, explicitUserConsent: true, noGameOrLiveActive: true, requireAuthenticode: false);
            Assert.Equal("HASH_OR_SIZE_MISMATCH", hashFail.ReasonCode);

            // 3. C-01 regression: public DownloadAndVerifyStageAsync ALWAYS enforces WinVerifyTrust Authenticode (rejects unsigned!)
            var authFail = await updater.DownloadAndVerifyStageAsync(validManifest, explicitUserConsent: true, noGameOrLiveActive: true);
            Assert.False(authFail.Succeeded);
            Assert.Equal("AUTHENTICODE_FAILED", authFail.ReasonCode);

            // 4. Exact SHA-256 download (internal fixture hook) succeeds & creates SQLite Online Backup
            var staged = await updater.DownloadAndVerifyStageInternalAsync(validManifest, explicitUserConsent: true, noGameOrLiveActive: true, requireAuthenticode: false);
            Assert.True(staged.Succeeded);
            Assert.Equal(exactSha, staged.ComputedSha256);
            Assert.NotNull(staged.BackupDatabasePath);
            Assert.True(File.Exists(staged.BackupDatabasePath));
        }
        finally
        {
            listener.Stop();
            try { await Task.WhenAny(serverTask, Task.Delay(500)); } catch { }
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AdminBrokerDispatcher_EnforcesConsentSandboxAndFailClosedGates()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite40_broker_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var dispatcher = new BrokerActionDispatcher(journal);
            string sid = "S-1-5-21-TEST";

            // Ping works
            var ping = await dispatcher.DispatchAsync(new BrokerRequest(1, "broker.ping", "nonce-1234567890123456", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false, []));
            Assert.True(ping.Accepted);

            // Missing explicitConsent=true rejected
            var noConsent = await dispatcher.DispatchAsync(new BrokerRequest(1, "power.plan.switch", "nonce-1234567890123457", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new() { ["targetPlanGuid"] = Guid.NewGuid().ToString("D") }));
            Assert.False(noConsent.Accepted);
            Assert.Equal("ERR_CONSENT_REQUIRED", noConsent.StatusCode);

            // Sandbox escape registry subkey rejected
            var badSubkey = await dispatcher.DispatchAsync(new BrokerRequest(1, "startup.thirdparty.preference", "nonce-1234567890123458", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new() { ["explicitConsent"] = "true", ["valueName"] = "Evil", ["runSubKeyOverride"] = @"Software\Microsoft\Windows\CurrentVersion\Policies" }));
            Assert.False(badSubkey.Accepted);
            Assert.Equal("ERR_FORBIDDEN_SUBKEY", badSubkey.StatusCode);

            // H-01 regression: unvalidated backupSubKeyOverride or partial override MUST be rejected!
            var badBackupSubkey = await dispatcher.DispatchAsync(new BrokerRequest(1, "startup.thirdparty.preference", "nonce-1234567890123461", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new() { ["explicitConsent"] = "true", ["valueName"] = "Evil", ["backupSubKeyOverride"] = @"Software\Microsoft\Windows\CurrentVersion\Run" }));
            Assert.False(badBackupSubkey.Accepted);
            Assert.Equal("ERR_FORBIDDEN_SUBKEY", badBackupSubkey.StatusCode);

            // H-02 regression: null Parameters in validator MUST fail closed!
            var val = new BrokerRequestValidator(sid);
            var (nullValid, _, nullCode, _) = val.ValidateRequest(new BrokerRequest(1, "power.plan.switch", "nonce-1234567890123462", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false, null!));
            Assert.False(nullValid);
            Assert.Equal("ERR_MISSING_PARAMS", nullCode);

            // Fail-closed driver install rejected
            var driverBlocked = await dispatcher.DispatchAsync(new BrokerRequest(1, "drivers.update.selected", "nonce-1234567890123459", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new() { ["explicitConsent"] = "true", ["present"] = "true", ["one_item"] = "true" }));
            Assert.False(driverBlocked.Accepted);
            Assert.Equal("BLOCKED_DRIVER_POLICY", driverBlocked.StatusCode);

            // Unconfigured update channel rejected
            var updBlocked = await dispatcher.DispatchAsync(new BrokerRequest(1, "app.update.install", "nonce-1234567890123460", Guid.NewGuid(), DateTimeOffset.UtcNow, sid, false,
                new() { ["explicitConsent"] = "true" }));
            Assert.False(updBlocked.Accepted);
            Assert.Equal("CHANNEL_NOT_CONFIGURED", updBlocked.StatusCode);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void TuningCenter_AlwaysBlocksCpuHardwareTuningAndBootOneClick()
    {
        var cap = new GpuTuningCapabilityEvidence("official_gpu_auto", true, true, true, true, true, true);
        Assert.Equal(ActionLifecycleState.Blocked, TuningCenterService.EvaluateGpuTuningRequest(cap with { Cpu = true }).State);
        Assert.Equal(ActionLifecycleState.Blocked, TuningCenterService.EvaluateGpuTuningRequest(cap with { OnBoot = true }).State);
        Assert.Equal(ActionLifecycleState.Blocked, TuningCenterService.EvaluateGpuTuningRequest(cap with { OneClick = true }).State);
        Assert.Equal(ActionLifecycleState.Blocked, TuningCenterService.EvaluateGpuTuningRequest(cap).State); // default fail-closed policy
    }
}
