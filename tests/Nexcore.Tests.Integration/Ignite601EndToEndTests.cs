using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Core.Optimization;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Integration;

/// <summary>
/// IGNITE 6.0.1 Real Loopback End-to-End Integration Tests:
/// - B04: Real HTTP loopback signed driver catalog -> ECDSA verification -> exact HWID/OS/Arch/Version matching
///        -> download -> SHA-256 + fail-closed Authenticode verification + tampering/replay/expiry/offline/zero-WUA proof
/// - B03: Real Guided Optimization Plan -> DNS cache flush + allowlisted %TEMP% (>24h) cleanup + measured delta + cancel safety
/// </summary>
public sealed class Ignite601EndToEndTests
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
    public async Task B04_IndependentDriverCatalog_FullLoopbackE2E_SignedMatch_Tamper_Replay_DownloadAndZeroWua()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"ignite601_drv_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string stagingDir = Path.Combine(tempRoot, "staging");

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pubPem = ecdsa.ExportSubjectPublicKeyInfoPem();

        byte[] fakeDriverPkg = new byte[64 * 1024];
        RandomNumberGenerator.Fill(fakeDriverPkg);
        string pkgSha = Convert.ToHexString(SHA256.HashData(fakeDriverPkg)).ToLowerInvariant();

        int port = GetFreeTcpPort();
        string baseUrl = $"http://127.0.0.1:{port}";

        byte[] BuildSignedManifest(long sequence, DateTimeOffset expiresUtc, string? overrideUrl, out byte[] sigBytes)
        {
            var manifest = new
            {
                configured = true,
                sequence,
                revoked = false,
                expires_utc = expiresUtc.ToString("O"),
                offers = new object[]
                {
                    // 1. Valid newer GPU driver matching exact PCI HWID
                    new
                    {
                        offer_id = "nv_rtx_56614",
                        vendor = "NVIDIA",
                        package_name = "NVIDIA Game Ready 566.14",
                        driver_class = "Display",
                        driver_version = "32.0.15.6614",
                        driver_date = "2026-11-10",
                        architecture = "win-x64",
                        min_os_build = 19044,
                        max_os_build = 28000,
                        hardware_ids = new[] { @"PCI\VEN_10DE&DEV_2684&SUBSYS_123410DE" },
                        download_url = overrideUrl ?? $"{baseUrl}/nv_56614.cab",
                        sha256 = pkgSha,
                        size_bytes = fakeDriverPkg.LongLength
                    },
                    // 2. Older/downgrade offer for same GPU -> MUST be ignored
                    new
                    {
                        offer_id = "nv_rtx_old",
                        vendor = "NVIDIA",
                        package_name = "NVIDIA Old 550.00",
                        driver_class = "Display",
                        driver_version = "31.0.15.5000",
                        driver_date = "2024-01-01",
                        architecture = "win-x64",
                        min_os_build = 19044,
                        max_os_build = 28000,
                        hardware_ids = new[] { @"PCI\VEN_10DE&DEV_2684&SUBSYS_123410DE" },
                        download_url = $"{baseUrl}/nv_56614.cab",
                        sha256 = pkgSha,
                        size_bytes = fakeDriverPkg.LongLength
                    },
                    // 3. Critical class (Firmware) -> MUST be rejected even on exact HWID match
                    new
                    {
                        offer_id = "fw_bios_block",
                        vendor = "OEM",
                        package_name = "System Firmware 9.9",
                        driver_class = "Firmware",
                        driver_version = "9.9.0.0",
                        driver_date = "2026-11-10",
                        architecture = "win-x64",
                        min_os_build = 19044,
                        max_os_build = 28000,
                        hardware_ids = new[] { @"UEFI\RES_{11111111-2222-3333-4444-555555555555}" },
                        download_url = $"{baseUrl}/nv_56614.cab",
                        sha256 = pkgSha,
                        size_bytes = fakeDriverPkg.LongLength
                    },
                    // 4. Wrong architecture (win-arm64) -> MUST be ignored on win-x64
                    new
                    {
                        offer_id = "nv_arm64_mismatch",
                        vendor = "NVIDIA",
                        package_name = "NVIDIA ARM64",
                        driver_class = "Display",
                        driver_version = "33.0.15.9999",
                        driver_date = "2026-11-10",
                        architecture = "win-arm64",
                        min_os_build = 19044,
                        max_os_build = 28000,
                        hardware_ids = new[] { @"PCI\VEN_10DE&DEV_2684&SUBSYS_123410DE" },
                        download_url = $"{baseUrl}/nv_56614.cab",
                        sha256 = pkgSha,
                        size_bytes = fakeDriverPkg.LongLength
                    }
                }
            };
            byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest));
            sigBytes = ecdsa.SignData(payload, HashAlgorithmName.SHA256);
            return payload;
        }

        byte[] validManifest = BuildSignedManifest(10, DateTimeOffset.UtcNow.AddDays(10), null, out byte[] validSig);
        byte[] expiredManifest = BuildSignedManifest(11, DateTimeOffset.UtcNow.AddHours(-2), null, out byte[] expiredSig);
        byte[] replayManifest = BuildSignedManifest(5, DateTimeOffset.UtcNow.AddDays(10), null, out byte[] replaySig);
        byte[] tamperedSig = validSig.ToArray();
        tamperedSig[0] ^= 0xFF;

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
                byte[]? body = path switch
                {
                    "/valid.json" => validManifest,
                    "/valid.json.sig" => validSig,
                    "/tampered.json" => validManifest,
                    "/tampered.json.sig" => tamperedSig,
                    "/expired.json" => expiredManifest,
                    "/expired.json.sig" => expiredSig,
                    "/replay.json" => replayManifest,
                    "/replay.json.sig" => replaySig,
                    "/nv_56614.cab" => fakeDriverPkg,
                    "/corrupt.cab" => Encoding.UTF8.GetBytes("TAMPERED_PACKAGE_BYTES"),
                    _ => null
                };
                if (body is null)
                {
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    continue;
                }
                ctx.Response.KeepAlive = false;
                ctx.Response.ContentLength64 = body.Length;
                await ctx.Response.OutputStream.WriteAsync(body);
                ctx.Response.Close();
            }
        });

        try
        {
            var devices = new List<DriverDeviceInfo>
            {
                new("PCI\\VEN_10DE&DEV_2684\\01", "NVIDIA RTX Test", "Display", "NVIDIA",
                    @"PCI\VEN_10DE&DEV_2684&SUBSYS_123410DE;PCI\VEN_10DE&DEV_2684",
                    "31.0.15.5123", "2024-03-01", "NVIDIA", true, true, false, 0,
                    DriverClassification.NoProblemReported, DriverOfferState.NotScanned, "", "OK"),
                new("UEFI\\RES\\01", "System Firmware", "Firmware", "OEM",
                    @"UEFI\RES_{11111111-2222-3333-4444-555555555555}",
                    "1.0.0.0", "2024-01-01", "OEM", true, true, false, 0,
                    DriverClassification.NoProblemReported, DriverOfferState.NotScanned, "", "OK")
            };

            // 1. Valid signed manifest -> matches ONLY the 1 valid newer GPU offer, 0 WUA calls, AND persists sequence=10 in SQLite WAL (P1-4)!
            string seqDb = Path.Combine(tempRoot, "driver_seq.db");
            using var seqJournal = new RecoveryJournalStore(seqDb);
            var cfgValid = new DriverFeedConfig(true, $"{baseUrl}/valid.json", pubPem, ["127.0.0.1"], LastAcceptedSequence: 9);
            var svcValid = new IndependentDriverCatalogService(cfgValid, allowLoopbackHttpForTesting: true, journal: seqJournal);
            var scanValid = await svcValid.RunDefaultIndependentScanAsync(devices, osBuild: 26100, architecture: "win-x64", ct: cts.Token);

            Assert.Equal("ignite_catalog", scanValid.ProviderUsed);
            Assert.Equal(0, scanValid.WuaInvocationsDuringScan);
            Assert.Equal(1, scanValid.MatchedOffersCount);
            Assert.NotNull(scanValid.MatchedOffers);
            Assert.Single(scanValid.MatchedOffers!);
            Assert.Equal("nv_rtx_56614", scanValid.MatchedOffers![0].Offer.OfferId);

            // P1-4 regression: new service instance with LastAcceptedSequence=0 reloads persisted seq=10 from journal and blocks replay of seq=10!
            var cfgRestart = cfgValid with { LastAcceptedSequence = 0 };
            var svcAfterRestart = new IndependentDriverCatalogService(cfgRestart, allowLoopbackHttpForTesting: true, journal: seqJournal);
            Assert.Equal(10, svcAfterRestart.EffectiveLastAcceptedSequence);
            var replayAfterRestart = await svcAfterRestart.RunDefaultIndependentScanAsync(devices, osBuild: 26100, architecture: "win-x64", ct: cts.Token);
            Assert.Equal("blocked", replayAfterRestart.ProviderUsed);
            Assert.Equal(0, replayAfterRestart.MatchedOffersCount);

            // 2. Download verification: unsigned synthetic CAB passes SHA-256 then MUST fail-closed on Authenticode & delete staging file!
            var dlUnsigned = await svcValid.DownloadAndVerifyDriverOfferAsync(scanValid.MatchedOffers[0].Offer, stagingDir, cts.Token);
            Assert.False(dlUnsigned.Succeeded);
            Assert.False(dlUnsigned.AuthenticodeVerified);
            Assert.Equal(pkgSha, dlUnsigned.ActualSha256);
            Assert.Contains("Authenticode", dlUnsigned.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Directory.GetFiles(stagingDir)); // Must clean up rejected file!

            // 3. Corrupted download (hash/size mismatch) MUST fail closed & clean up!
            var corruptOffer = scanValid.MatchedOffers[0].Offer with { DownloadUrl = $"{baseUrl}/corrupt.cab" };
            var dlCorrupt = await svcValid.DownloadAndVerifyDriverOfferAsync(corruptOffer, stagingDir, cts.Token);
            Assert.False(dlCorrupt.Succeeded);
            Assert.Contains("Integridade", dlCorrupt.Summary, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Directory.GetFiles(stagingDir));

            // 4. Tampered signature -> BLOCKED, 0 offers, 0 WUA calls!
            var cfgTampered = cfgValid with { ManifestUrl = $"{baseUrl}/tampered.json" };
            var scanTampered = await new IndependentDriverCatalogService(cfgTampered, allowLoopbackHttpForTesting: true)
                .RunDefaultIndependentScanAsync(devices, osBuild: 26100, ct: cts.Token);
            Assert.Equal("blocked", scanTampered.ProviderUsed);
            Assert.Equal(0, scanTampered.MatchedOffersCount);
            Assert.Equal(0, scanTampered.WuaInvocationsDuringScan);

            // 5. Expired manifest -> BLOCKED!
            var cfgExpired = cfgValid with { ManifestUrl = $"{baseUrl}/expired.json" };
            var scanExpired = await new IndependentDriverCatalogService(cfgExpired, allowLoopbackHttpForTesting: true)
                .RunDefaultIndependentScanAsync(devices, osBuild: 26100, ct: cts.Token);
            Assert.Equal("blocked", scanExpired.ProviderUsed);
            Assert.Equal(0, scanExpired.MatchedOffersCount);

            // 6. Monotonic sequence replay (seq 5 <= last 9) -> BLOCKED!
            var cfgReplay = cfgValid with { ManifestUrl = $"{baseUrl}/replay.json" };
            var scanReplay = await new IndependentDriverCatalogService(cfgReplay, allowLoopbackHttpForTesting: true)
                .RunDefaultIndependentScanAsync(devices, osBuild: 26100, ct: cts.Token);
            Assert.Equal("blocked", scanReplay.ProviderUsed);
            Assert.Equal(0, scanReplay.MatchedOffersCount);

            // 7. Offline / unreachable catalog -> honest catalog_unavailable, 0 WUA fallback!
            var cfgOffline = cfgValid with { ManifestUrl = $"{baseUrl}/missing_404.json" };
            var scanOffline = await new IndependentDriverCatalogService(cfgOffline, allowLoopbackHttpForTesting: true)
                .RunDefaultIndependentScanAsync(devices, osBuild: 26100, ct: cts.Token);
            Assert.Equal("catalog_unavailable", scanOffline.ProviderUsed);
            Assert.Equal(0, scanOffline.WuaInvocationsDuringScan);
        }
        finally
        {
            cts.Cancel();
            try { listener.Abort(); } catch { }
            try { await serverTask; } catch { }
            try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public async Task B03_GuidedOptimization_ExecutesRealDnsFlushAndOldTempCleanup_WithBeforeAfterReport()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite601_b03_{Guid.NewGuid():N}.db");
        string igniteTempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp");
        Directory.CreateDirectory(igniteTempDir);
        string oldTempFile = Path.Combine(igniteTempDir, $"ignite601_old_{Guid.NewGuid():N}.tmp");
        string freshTempFile = Path.Combine(igniteTempDir, $"ignite601_fresh_{Guid.NewGuid():N}.tmp");

        try
        {
            await File.WriteAllBytesAsync(oldTempFile, new byte[8192]);
            File.SetLastWriteTimeUtc(oldTempFile, DateTime.UtcNow.AddHours(-30)); // >24h -> MUST be cleaned
            await File.WriteAllBytesAsync(freshTempFile, new byte[4096]);
            File.SetLastWriteTimeUtc(freshTempFile, DateTime.UtcNow.AddMinutes(-5)); // <24h -> MUST be preserved!

            using var journal = new RecoveryJournalStore(tempDb);
            var inv = new SystemInventoryProvider();
            using var hw = new HardwareMetricsProvider(inv);
            var orch = new GuidedOptimizationOrchestrator(
                inv, hw, new PowerPlanService(),
                new StartupInventoryService(), new StorageCleanupService(),
                new PrivacyAndRegistryService(), journal);

            var plan = await orch.PreparePlanAsync("Teste B03", retentionDays: 90, detectedConflicts: []);
            Assert.Contains(plan.ActionableUnits, u => u.UnitId == "unit.dns.cache.flush");
            Assert.Contains(plan.ActionableUnits, u => u.UnitId == "unit.temp.allowlisted");
            Assert.NotNull(plan.FrozenTempCandidates);
            Assert.Contains(plan.FrozenTempCandidates!, f => f.FullPath.Equals(oldTempFile, StringComparison.OrdinalIgnoreCase));

            // P1-3 & P2-2 regression: tampered PlanHash MUST be blocked fail-closed!
            var tamperedPlan = plan with { PlanHash = new string('A', 64) };
            var tamperedReport = await orch.ExecuteApprovedPlanAsync(tamperedPlan, 90, [], new SyncProgress(_ => { }), CancellationToken.None);
            Assert.Equal(FlowPhaseState.Blocked, tamperedReport.TerminalState);
            Assert.True(File.Exists(oldTempFile)); // Must NOT delete anything on tampered plan!

            var progressEvents = new List<GuidedStepProgress>();
            var progress = new SyncProgress(progressEvents.Add);
            var report = await orch.ExecuteApprovedPlanAsync(plan, 90, [], progress, CancellationToken.None);

            Assert.Equal(FlowPhaseState.Done, report.TerminalState);
            Assert.True(report.VerifiedUnits >= 4);
            Assert.NotNull(report.SnapshotId);
            Assert.False(File.Exists(oldTempFile));    // >24h file ACTUALLY deleted!
            Assert.True(File.Exists(freshTempFile));   // <24h file SAFELY preserved!
            Assert.Contains(report.BeforeAfterComparison, r => r.MetricName.Contains("DNS", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(report.BeforeAfterComparison, r => r.MetricName.Contains("%TEMP%", StringComparison.OrdinalIgnoreCase));
            Assert.True(progressEvents.Count >= 4);
        }
        finally
        {
            try { if (File.Exists(oldTempFile)) File.Delete(oldTempFile); } catch { }
            try { if (File.Exists(freshTempFile)) File.Delete(freshTempFile); } catch { }
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void V603_UserPrivacyHkcu_AppliesReadsBack_RestoresViaCas_AndRespectsExternalDrift()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite603_priv_{Guid.NewGuid():N}.db");
        string sandboxRoot = $@"Software\IGNITE\TestSandbox\Privacy603_{Guid.NewGuid():N}";
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);
            var svc = new PrivacyAndRegistryService();

            // Seed one pre-existing DWORD=1 value (AdvertisingInfo) while leaving BingSearchEnabled absent
            using (var seedKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"{sandboxRoot}\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", true))
            {
                seedKey.SetValue("Enabled", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }

            // 1. Without consent -> blocked fail-closed
            var noConsent = svc.ApplyUserPrivacyTogglesVerified(journal, ["privacy.advertising_id"], explicitUserConfirmed: false, sandboxRootPrefix: sandboxRoot);
            Assert.False(noConsent.Succeeded);
            Assert.Equal(0, noConsent.AppliedAndVerifiedCount);

            // 2. Unknown toggle ID -> rejected fail-closed
            var badId = svc.ApplyUserPrivacyTogglesVerified(journal, ["privacy.hklm_forbidden"], explicitUserConfirmed: true, sandboxRootPrefix: sandboxRoot);
            Assert.False(badId.Succeeded);
            Assert.Equal(1, badId.FailedCount);

            // 3. Apply all 10 curated HKCU privacy/ads/Bing/Copilot toggles cleanly
            var allIds = PrivacyAndRegistryService.SafeUserPrivacyToggles.Select(s => s.Id).ToList();
            var applied = svc.ApplyUserPrivacyTogglesVerified(journal, allIds, explicitUserConfirmed: true, sandboxRootPrefix: sandboxRoot);
            Assert.True(applied.Succeeded);
            Assert.Equal(10, applied.AppliedAndVerifiedCount);
            Assert.Equal(0, applied.FailedCount);

            var postInspect = svc.InspectUserPrivacyToggles(sandboxRoot);
            Assert.All(postInspect, s => Assert.True(s.IsAlreadyOptimized));

            // 4. Simulate manual external drift on ShowCopilotButton (user turned it back to 1 outside IGNITE)
            using (var driftKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey($@"{sandboxRoot}\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", true))
            {
                driftKey.SetValue("ShowCopilotButton", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }

            // 5. Compare-and-Swap restore: restores 9 untouched values (AdvertisingInfo->1, BingSearch->deleted) and preserves the 1 drifted value!
            var restored = svc.RestoreUserPrivacyTogglesCas(journal, explicitUserConfirmed: true, sandboxRootPrefix: sandboxRoot);
            Assert.True(restored.Succeeded);
            Assert.Equal(9, restored.RestoredCount);
            Assert.Equal(1, restored.SkippedDriftCount);
            Assert.Equal(0, restored.FailedCount);

            using (var advKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"{sandboxRoot}\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", false))
            {
                Assert.Equal(1, advKey?.GetValue("Enabled"));
            }
            using (var bingKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"{sandboxRoot}\Software\Microsoft\Windows\CurrentVersion\Search", false))
            {
                Assert.Null(bingKey?.GetValue("BingSearchEnabled"));
            }
            using (var copKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey($@"{sandboxRoot}\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", false))
            {
                Assert.Equal(1, copKey?.GetValue("ShowCopilotButton")); // External manual change respected!
            }
        }
        finally
        {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(sandboxRoot, throwOnMissingSubKey: false); } catch { }
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    private sealed class SyncProgress(Action<GuidedStepProgress> cb) : IProgress<GuidedStepProgress>
    {
        public void Report(GuidedStepProgress value) => cb(value);
    }
}
