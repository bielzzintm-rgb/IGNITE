using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

public sealed class UpdateServerEndToEndTests
{
    private static int GetFreeTcpPort()
    {
        using var tcp = new TcpListener(IPAddress.Loopback, 0);
        tcp.Start();
        int port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        tcp.Stop();
        return port;
    }

    [Fact]
    public async Task LiveLoopbackUpdateServer_EcdsaSignedManifest_CheckDownloadProgressVerifyAndBackup_SucceedsOnDevChannel()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ignite_upd_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string dbPath = Path.Combine(tempRoot, "journal.db");
        string stagingDir = Path.Combine(tempRoot, "staging");
        string cfgDir = Path.Combine(tempRoot, "appdir");
        Directory.CreateDirectory(Path.Combine(cfgDir, "config"));

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        // Synthetic 256 KiB installer payload
        byte[] installerBytes = new byte[256 * 1024];
        RandomNumberGenerator.Fill(installerBytes);
        string installerSha = Convert.ToHexString(SHA256.HashData(installerBytes)).ToLowerInvariant();

        int port = GetFreeTcpPort();
        string baseUrl = $"http://127.0.0.1:{port}";

        var manifestObj = new Dictionary<string, object?>
        {
            ["schema"] = 1,
            ["version"] = "5.6.0",
            ["sequence"] = 4,
            ["channel"] = "dev",
            ["rid"] = "win-x64",
            ["min_os_build"] = 19044,
            ["issued_utc"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
            ["expires_utc"] = DateTimeOffset.UtcNow.AddDays(30).ToString("O"),
            ["asset_name"] = "IGNITE_Setup_x64.exe",
            ["asset_url"] = $"{baseUrl}/IGNITE_Setup_x64.exe",
            ["asset_size"] = installerBytes.LongLength,
            ["asset_sha256"] = installerSha,
            ["publisher_policy"] = "CN=IGNITE Project",
            ["example_only"] = false,
            ["release_notes"] = "End-to-end test release 5.6.0"
        };
        byte[] manifestBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifestObj));
        string sigB64 = Convert.ToBase64String(ecdsa.SignData(manifestBytes, HashAlgorithmName.SHA256));

        // Write channel config and verify LoadChannelConfigFromAppDirectory
        var channelCfg = new Dictionary<string, object?>
        {
            ["configured"] = true,
            ["channel"] = "dev",
            ["feed_url"] = $"{baseUrl}/manifest.json",
            ["pinned_manifest_key"] = pubPem,
            ["allow_unsigned_dev_installer"] = true
        };
        File.WriteAllText(Path.Combine(cfgDir, "config", "update_channel.json"), JsonSerializer.Serialize(channelCfg));

        var loadedPolicy = AppUpdaterService.LoadChannelConfigFromAppDirectory(cfgDir);
        Assert.True(loadedPolicy.Configured);
        Assert.Equal("dev", loadedPolicy.Channel);
        Assert.True(loadedPolicy.AllowUnsignedDevInstaller);

        using var listener = new HttpListener();
        listener.Prefixes.Add($"{baseUrl}/");
        listener.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var serverTask = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch { break; }

                string path = ctx.Request.Url?.AbsolutePath ?? "/";
                byte[]? payload = path switch
                {
                    "/manifest.json" => manifestBytes,
                    "/manifest.json.sig" => Encoding.UTF8.GetBytes(sigB64),
                    "/IGNITE_Setup_x64.exe" => installerBytes,
                    _ => null
                };
                if (payload is null)
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    continue;
                }
                ctx.Response.KeepAlive = false;
                ctx.Response.ContentLength64 = payload.Length;
                await ctx.Response.OutputStream.WriteAsync(payload);
                ctx.Response.Close();
            }
        });

        try
        {
            var journal = new RecoveryJournalStore(dbPath);
            var current = new CurrentAppBuildInfo("5.5.0", 3, "dev", "win-x64", 26300, "CN=IGNITE Project");
            using var updater = new AppUpdaterService(journal, loadedPolicy, current, stagingRoot: stagingDir, allowLoopbackHttpForTesting: true);

            // 1. Check live endpoint
            var check = await updater.CheckForUpdatesAsync(cancellationToken: cts.Token);
            Assert.True(check.ChannelConfigured);
            Assert.True(check.UpdateAvailable);
            Assert.NotNull(check.Manifest);
            Assert.Equal("5.6.0", check.Manifest!.Version);

            // 2. Download & verify with real streaming progress
            var reportedPercents = new List<double>();
            var progress = new Progress<UpdateDownloadProgress>(p => reportedPercents.Add(p.Percent));
            var stage = await updater.DownloadAndVerifyStageAsync(
                check.Manifest,
                explicitUserConsent: true,
                noGameOrLiveActive: true,
                progress: progress,
                cancellationToken: cts.Token);

            Assert.True(stage.Succeeded, stage.Summary);
            Assert.Equal(installerSha, stage.ComputedSha256);
            Assert.False(stage.AuthenticodeValid); // Unsigned synthetic payload on explicit dev channel
            Assert.True(File.Exists(stage.StagedInstallerPath));
            Assert.True(File.Exists(stage.BackupDatabasePath));

            // 3. Verify stable channel ALWAYS blocks unsigned installer even if config tried to set allow_unsigned_dev_installer=true
            var stablePolicy = loadedPolicy with { Channel = "stable", AllowUnsignedDevInstaller = true };
            var stableBuild = current with { Channel = "stable" };
            using var stableUpdater = new AppUpdaterService(journal, stablePolicy, stableBuild, stagingRoot: stagingDir, allowLoopbackHttpForTesting: true);
            var stableStage = await stableUpdater.DownloadAndVerifyStageAsync(
                check.Manifest with { Channel = "stable" },
                explicitUserConsent: true,
                noGameOrLiveActive: true,
                cancellationToken: cts.Token);
            Assert.False(stableStage.Succeeded);
            Assert.Equal("AUTHENTICODE_FAILED", stableStage.ReasonCode);
        }
        finally
        {
            cts.Cancel();
            try { listener.Abort(); } catch { }
            try { listener.Close(); } catch { }
            try { await serverTask.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }
}
