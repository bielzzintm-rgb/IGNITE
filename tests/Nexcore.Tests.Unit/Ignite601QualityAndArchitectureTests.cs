using System.Reflection;
using System.Text.Json;
using Nexcore.AdminBroker;
using Nexcore.Benchmark;
using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Core.Navigation;
using Nexcore.Hardware.Providers;
using Nexcore.Recovery;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Unit;

/// <summary>
/// IGNITE 6.0.1 Quality Recovery Unit &amp; Architecture Coupling Verification Suite:
/// - Q01-05: Strict acyclic layered architecture &amp; zero forbidden references
/// - B05: PERFBOOSTMODE + PROCFREQMAX factory boost composition preserving DC/OEM
/// - B06: Decoupled thermal telemetry gate blocking MaximumAc when sensor absent/stale/over-temp
/// - B07: Strict separation of static Registry base clock vs measured live CPU frequency
/// - B08: Single central versioned ServiceSelectionPolicyCatalog (deny-by-default) shared by UI and Broker
/// </summary>
public sealed class Ignite601QualityAndArchitectureTests
{
    [Fact]
    public void Q01_05_ArchitectureLayering_CoreHasNoUiOrWindowsDependencies_AndNoForbiddenRefs()
    {
        Assembly coreAsm = typeof(ActionDefinition).Assembly;
        Assembly hwAsm = typeof(HardwareMetricsProvider).Assembly;
        Assembly recAsm = typeof(RecoveryJournalStore).Assembly;
        Assembly winAsm = typeof(NativeCpuBoostService).Assembly;
        Assembly brokerAsm = typeof(BrokerActionDispatcher).Assembly;

        string[] coreRefs = coreAsm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.DoesNotContain(coreRefs, n => n.Equals("Nexcore.Desktop", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, n => n.Equals("Nexcore.Windows", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, n => n.Equals("Nexcore.Hardware", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, n => n.Equals("Nexcore.AdminBroker", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, n => n.Equals("PresentationFramework", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(coreRefs, n => n.Equals("PresentationCore", StringComparison.OrdinalIgnoreCase));

        string[] hwRefs = hwAsm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.DoesNotContain(hwRefs, n => n.Equals("Nexcore.Desktop", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(hwRefs, n => n.Equals("Nexcore.Windows", StringComparison.OrdinalIgnoreCase));

        string[] recRefs = recAsm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.DoesNotContain(recRefs, n => n.Equals("Nexcore.Desktop", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(recRefs, n => n.Equals("Nexcore.Windows", StringComparison.OrdinalIgnoreCase));

        string[] winRefs = winAsm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.DoesNotContain(winRefs, n => n.Equals("Nexcore.Desktop", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(winRefs, n => n.Equals("PresentationFramework", StringComparison.OrdinalIgnoreCase));

        string[] brokerRefs = brokerAsm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
        Assert.DoesNotContain(brokerRefs, n => n.Equals("Nexcore.Desktop", StringComparison.OrdinalIgnoreCase));

        // Zero forbidden kernel-driver or insecure telemetry packages across all assemblies
        string[] forbidden = ["LibreHardwareMonitorLib", "OpenHardwareMonitorLib", "WinRing0", "InpOut", "PawnIO"];
        foreach (var asm in new[] { coreAsm, hwAsm, recAsm, winAsm, brokerAsm })
        {
            string[] refs = asm.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();
            foreach (string bad in forbidden)
            {
                Assert.DoesNotContain(refs, r => r.Contains(bad, StringComparison.OrdinalIgnoreCase));
            }
        }
    }

    [Fact]
    public void Q01_05_BrokerAllowlist_StrictTyped36Ops_NoWildcardsOrShells()
    {
        Assert.True(BrokerConstants.AllowlistedOperations.Count >= 36);
        foreach (string op in BrokerConstants.AllowlistedOperations)
        {
            Assert.False(string.IsNullOrWhiteSpace(op));
            Assert.DoesNotContain("*", op, StringComparison.Ordinal);
            Assert.DoesNotContain("cmd", op, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("powershell", op, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("exec", op, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Q01_CatalogIntegrity_127ActionsLoadedCleanly()
    {
        string repoRoot = FindRepoRoot();
        string actionsPath = Path.Combine(repoRoot, "catalog", "actions.json");
        Assert.True(File.Exists(actionsPath));
        using var doc = JsonDocument.Parse(File.ReadAllText(actionsPath));
        int count = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.GetArrayLength()
            : doc.RootElement.GetProperty("actions").GetArrayLength();
        Assert.True(count >= 127, $"Expected >= 127 catalog actions, found {count}");
    }

    [Fact]
    public void B05_ComposePowerProfile_FactoryBoost_RestoresDisabledBoostAndClearsArtificialFreqCap_PreservingDcAndParking()
    {
        var cur = new PowerProfileValues(
            MinAcPercent: 5,
            MaxAcPercent: 85,
            EppAc: 60,
            ParkMinAcPercent: 40,
            MinDcPercent: 5,
            MaxDcPercent: 70,
            BoostModeAc: 0,       // Artificially disabled
            FreqMaxCapMhzAc: 2400 // Artificial MHz cap
        );

        var factoryBoost = Ignite55Contracts.ComposePowerProfile(
            oem: cur,
            existingManaged: null,
            energyMode: "factory_boost",
            parkingMinAc: null,
            onAcPower: true,
            capabilityVerified: true,
            consent: true,
            homologated: true,
            sensorHealthy: true);
        Assert.NotNull(factoryBoost);
        Assert.Equal(2, factoryBoost!.BoostModeAc);         // Restores factory Aggressive/Enabled boost (2)
        Assert.Equal(0, factoryBoost.FreqMaxCapMhzAc);     // Removes artificial cap (0 = OEM factory limit)
        Assert.Equal(100, factoryBoost.MaxAcPercent);
        Assert.Equal(cur.EppAc, factoryBoost.EppAc);
        Assert.Equal(cur.ParkMinAcPercent, factoryBoost.ParkMinAcPercent); // Core parking preserved separately
        Assert.Equal(cur.MinDcPercent, factoryBoost.MinDcPercent);         // Battery DC untouched
        Assert.Equal(cur.MaxDcPercent, factoryBoost.MaxDcPercent);         // Battery DC untouched

        // Preserves valid non-disabled OEM boost mode (e.g. Efficient Aggressive = 4)
        var oemBoost = cur with { BoostModeAc = 4, FreqMaxCapMhzAc = 0 };
        var kept = Ignite55Contracts.ComposePowerProfile(
            oem: oemBoost, existingManaged: null, energyMode: "factory_boost", parkingMinAc: null,
            onAcPower: true, capabilityVerified: true, consent: true, homologated: true, sensorHealthy: true);
        Assert.NotNull(kept);
        Assert.Equal(4, kept!.BoostModeAc);
        Assert.Equal(0, kept.FreqMaxCapMhzAc);
    }

    [Fact]
    public void B06_NativeCpuBoost_ThermalSensorDecoupled_HardBlocksMaximumAcWhenAbsentStaleOrOverTemp()
    {
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite601_b06_{Guid.NewGuid():N}.db");
        try
        {
            using var journal = new RecoveryJournalStore(tempDb);

            // 1. Absent thermal sensor (default fail-closed behavior) MUST block MaximumAc!
            var noSensorSvc = new NativeCpuBoostService(journal, thermalProvider: () => ThermalTelemetryReading.Unavailable("Sem sensor oficial"));
            var capNoSensor = noSensorSvc.InspectCapabilities();
            Assert.False(capNoSensor.ThermalTelemetryHealthy);
            Assert.False(capNoSensor.SensorHealthy);
            var prevNoSensor = noSensorSvc.BuildPreview(CpuBoostPresetKind.MaximumAc, capNoSensor);
            Assert.False(prevNoSensor.IsEligible);
            Assert.Contains("térmic", prevNoSensor.EligibilityReason, StringComparison.OrdinalIgnoreCase);

            // 2. Stale thermal reading (>15s old) MUST block MaximumAc!
            var staleSvc = new NativeCpuBoostService(journal, thermalProvider: () =>
                new ThermalTelemetryReading(true, 58.0, "OfficialSensor", DateTimeOffset.UtcNow.AddSeconds(-45)));
            var capStale = staleSvc.InspectCapabilities();
            Assert.False(capStale.ThermalTelemetryHealthy);
            Assert.False(staleSvc.BuildPreview(CpuBoostPresetKind.MaximumAc, capStale).IsEligible);

            // 3. Over-temperature (>=90 °C) MUST block MaximumAc!
            var hotSvc = new NativeCpuBoostService(journal, thermalProvider: () =>
                new ThermalTelemetryReading(true, 93.5, "OfficialSensor", DateTimeOffset.UtcNow));
            var capHot = hotSvc.InspectCapabilities();
            Assert.False(capHot.ThermalTelemetryHealthy);
            Assert.False(hotSvc.BuildPreview(CpuBoostPresetKind.MaximumAc, capHot).IsEligible);

            // 4. Fresh safe reading (62 °C, 1s old) makes ThermalTelemetryHealthy == true!
            var safeSvc = new NativeCpuBoostService(journal, thermalProvider: () =>
                new ThermalTelemetryReading(true, 62.0, "OfficialSensor", DateTimeOffset.UtcNow));
            var capSafe = safeSvc.InspectCapabilities();
            Assert.True(capSafe.ThermalTelemetryHealthy);
            Assert.True(capSafe.SensorHealthy);

            // 5. P0-1 regression: PowerPlanService.ApplyMaximumAcProfileVerified MUST fail closed without verifiedThermalTelemetry!
            var pps = new PowerPlanService();
            var directBlocked = pps.ApplyMaximumAcProfileVerified(hasConflictingOptimizers: false, verifiedThermalTelemetry: false);
            Assert.False(directBlocked.Succeeded);
            Assert.Equal(ActionLifecycleState.Blocked, directBlocked.State);
            Assert.Contains("térmica", directBlocked.Summary, StringComparison.OrdinalIgnoreCase);

            // 6. P1-R1 regression: RestorePreviousCas on already RolledBack ledger entry MUST return Blocked without mutating OEM scheme!
            string oemState = $"{Guid.NewGuid():D}|5|100|50|100|5|100|2|0";
            journal.UpsertLedgerEntry(ActionLedgerEntry.Create(
                actionId: "power.profile.adaptive", scope: "cpu_boost_powrprof", targetKey: "ignite_clone",
                userSid: null, hardwareFingerprint: "test", capabilityState: "Supported", planHash: "h1",
                consentUtc: DateTimeOffset.UtcNow, beforeValue: oemState, afterValue: oemState,
                durability: ActionDurability.PersistedNative, lifecycleState: ActionLifecycleState.RolledBack,
                owner: "IGNITE", lastKnownGood: oemState, failureCount: 0, snapshotId: "snap1"));
            var secondRestore = safeSvc.RestorePreviousCas(explicitConsent: true);
            Assert.False(secondRestore.Succeeded);
            Assert.Equal(ActionLifecycleState.Blocked, secondRestore.LifecycleState);
            Assert.Contains("já foi restaurado", secondRestore.Summary, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void B07_HardwareMetricsProvider_NeverLabelsRegistryStaticBaseClockAsValidObservedFrequency()
    {
        using var provider = new HardwareMetricsProvider(new SystemInventoryProvider());
        var snap = provider.SampleCpu();
        if (snap.FrequencyMhz.HasValidValue)
        {
            Assert.Equal(MetricQuality.Valid, snap.FrequencyMhz.Quality);
            Assert.DoesNotContain("Registry.BaseClock", snap.FrequencyMhz.Provider, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal(MetricQuality.Unavailable, snap.FrequencyMhz.Quality);
        }
    }

    [Fact]
    public async Task B08_ServiceSelectionPolicy_SingleCentralAuthority_DenyByDefaultInCatalogAndBroker()
    {
        string repoRoot = FindRepoRoot();
        string tempDb = Path.Combine(Path.GetTempPath(), $"ignite601_b08_{Guid.NewGuid():N}.db");
        try
        {
            var defaultPolicy = ServiceSelectionPolicyCatalog.LoadFromCatalogOrFailClosed(repoRoot);
            Assert.True(defaultPolicy.LoadedFromCatalog);
            Assert.Equal(18, defaultPolicy.DefaultWriteAllowlist.Count);
            Assert.Equal(30, defaultPolicy.DiscoveryHints.Count);

            // Every centrally allowlisted service must be non-protected and in ConservativeAllowlist
            foreach (string svcName in defaultPolicy.DefaultWriteAllowlist)
            {
                Assert.False(OptionalServicesDebloatService.IsProtectedService(svcName));
                Assert.Contains(OptionalServicesDebloatService.ConservativeAllowlist, c => c.ServiceName.Equals(svcName, StringComparison.OrdinalIgnoreCase));
            }

            // Unlisted discovery hints & critical services MUST remain deny-by-default!
            Assert.False(defaultPolicy.IsAuthorizedForWrite("WSearch"));
            Assert.False(defaultPolicy.IsAuthorizedForWrite("SysMain"));
            Assert.False(defaultPolicy.IsAuthorizedForWrite("DiagTrack"));
            Assert.False(defaultPolicy.IsAuthorizedForWrite("WinDefend"));

            // AdminBroker MUST enforce the exact same central deny-by-default policy when passed an empty policy or unlisted service!
            using var journal = new RecoveryJournalStore(tempDb);
            var emptyPolicy = ServiceSelectionPolicyCatalog.CreateExplicit([]);
            var dispatcher = new BrokerActionDispatcher(journal, servicePolicy: emptyPolicy);
            var req = new BrokerRequest(
                ProtocolVersion: 1,
                OperationId: "service.optional.native.manual",
                Nonce: Guid.NewGuid().ToString("N"),
                CorrelationId: Guid.NewGuid(),
                IssuedUtc: DateTimeOffset.UtcNow,
                CallerSid: "S-1-5-21-TEST",
                DryRun: false,
                Parameters: new Dictionary<string, string>
                {
                    ["explicitConsent"] = "true",
                    ["serviceName"] = "MapsBroker"
                });
            var resp = await dispatcher.DispatchAsync(req);
            Assert.False(resp.Accepted);
            Assert.Equal("BLOCKED_POLICY_NOT_HOMOLOGATED", resp.StatusCode);

            // Explicit policy authorizes ONLY explicitly listed non-protected service; protected services ALWAYS stay blocked!
            var explicitPolicy = ServiceSelectionPolicyCatalog.CreateExplicit(["MapsBroker", "WinDefend"]);
            Assert.True(explicitPolicy.IsAuthorizedForWrite("MapsBroker"));
            Assert.False(explicitPolicy.IsAuthorizedForWrite("Fax"));
            Assert.True(OptionalServicesDebloatService.IsProtectedService("WinDefend"));
        }
        finally
        {
            try { if (File.Exists(tempDb)) File.Delete(tempDb); } catch { }
        }
    }

    [Fact]
    public void V602_LiveFpsSlidingWindow_RapidlyConvergesOn40FpsDrop_InsteadOf50sLag()
    {
        using var svc = new PresentMonLiveCaptureService();
        long t = 10_000;

        // 1,200 frames at 144 FPS (~6.944 ms/frame)
        for (int i = 0; i < 1200; i++)
        {
            t += 7;
            svc.IngestLiveFrameSample(4242, "TestGame", 1000.0 / 144.0, isDirectDxgiOrD3d9: true, tickMsOverride: t);
        }
        var highSnap = svc.GetCurrentSnapshot(t);
        Assert.NotNull(highSnap.PresentedFps);
        Assert.InRange(highSnap.PresentedFps!.Value, 140.0, 148.0);
        Assert.False(highSnap.IsPreliminary);

        // Sudden real drop to 40 FPS (25.0 ms/frame) for just 1.0 second (40 frames)
        for (int i = 0; i < 40; i++)
        {
            t += 25;
            svc.IngestLiveFrameSample(4242, "TestGame", 25.0, isDirectDxgiOrD3d9: true, tickMsOverride: t);
        }

        // Instantaneous live FPS MUST converge to ~40 FPS immediately within 1s (previously took 50s!)
        var dropSnap = svc.GetCurrentSnapshot(t);
        Assert.NotNull(dropSnap.PresentedFps);
        Assert.InRange(dropSnap.PresentedFps!.Value, 39.0, 41.0);
        Assert.Equal(1240, dropSnap.SampleCount);
        Assert.NotNull(dropSnap.OnePercentLowFps);
        Assert.NotNull(dropSnap.P99FrametimeMs);
    }

    [Fact]
    public void V602_PowerPlan_ReadsRealHostPerfEppAndSleepTimeout()
    {
        var pps = new PowerPlanService();
        var diag = pps.InspectDiagnostics();
        Assert.NotNull(diag.ActiveSchemeGuid);
        Assert.Contains(diag.MaximumAcPreviewRows, r => r.SettingKey == "STANDBYIDLE");
        Assert.Contains(diag.MaximumAcPreviewRows, r => r.SettingKey == "PERFEPP");
    }

    [Fact]
    public void V602_NavigationRegistry_IntegratesDebloatInsidePerformanceWithoutBreakingAreas()
    {
        var perf = NavigationRegistry.GetArea("performance");
        Assert.Contains("F07", perf.ScreenIds);
        Assert.Equal(11, NavigationRegistry.PrimaryAreas.Count);
    }

    [Fact]
    public void V603_RecommendedBloatApps_IncludesCopilotClipchampBing_AndNeverMatchesProtectedShell()
    {
        var copilot = new InstalledAppInfo("appx:user:Microsoft.Copilot_1.0_x64__8wekyb3d8bbwe", "Microsoft Copilot", "Microsoft", "1.0", "Usuário atual (AppX)", "AppX/MSIX", false, true, AppRemovalState.Removable, "Opcional (AppX)", "Removível");
        var clipchamp = new InstalledAppInfo("appx:user:Clipchamp.Clipchamp_1.0_x64__yxz", "Clipchamp", "Microsoft", "1.0", "Usuário atual (AppX)", "AppX/MSIX", false, true, AppRemovalState.Removable, "Opcional (AppX)", "Removível");
        var bingNews = new InstalledAppInfo("appx:user:Microsoft.BingNews_1.0_x64__8we", "Bing News", "Microsoft", "1.0", "Usuário atual (AppX)", "AppX/MSIX", false, true, AppRemovalState.Removable, "Opcional (AppX)", "Removível");
        var peopleHost = new InstalledAppInfo("appx:user:Microsoft.Windows.PeopleExperienceHost_10.0_neutral__cw5", "PeopleExperienceHost", "Microsoft", "10.0", "Usuário atual (AppX)", "AppX/MSIX", false, true, AppRemovalState.Removable, "Sistema/AppX", "Protegido");
        var webView = new InstalledAppInfo("win32:m:webview2", "Microsoft Edge WebView2 Runtime", "Microsoft", "130.0", "Máquina", "Win32", true, false, AppRemovalState.Protected, "Sistema", "Protegido");

        Assert.True(AppInventoryService.IsSafeRecommendedBloatApp(copilot));
        Assert.True(AppInventoryService.IsSafeRecommendedBloatApp(clipchamp));
        Assert.True(AppInventoryService.IsSafeRecommendedBloatApp(bingNews));
        Assert.False(AppInventoryService.IsSafeRecommendedBloatApp(peopleHost));
        Assert.False(AppInventoryService.IsSafeRecommendedBloatApp(webView));
        Assert.Equal(10, PrivacyAndRegistryService.SafeUserPrivacyToggles.Count);
    }

    [Fact]
    public void V604_Windows11InstallerHardening_Manifests_NoRunTouchOnInstall_AndArtifactSigningReady()
    {
        string repoRoot = FindRepoRoot();

        // 1. Inno Setup installer must NOT open HKCU\Run during installation (clean up strictly on uninstall)
        //    and must support SignedUninstaller=yes for Windows 11 Smart App Control signed builds
        string iss = File.ReadAllText(Path.Combine(repoRoot, "installer", "IGNITE.iss"));
        Assert.DoesNotContain("[Registry]", iss, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("RegDeleteValue(HKEY_CURRENT_USER", iss, StringComparison.Ordinal);
        Assert.Contains("SignedUninstaller=yes", iss, StringComparison.Ordinal);
        Assert.Contains("SignTool={#SIGN_TOOL_NAME}", iss, StringComparison.Ordinal);

        // 2. Both IGNITE.exe and Ignite.AdminBroker.exe must have explicit Win10/11 compatibility manifests (v6.0.4.0, asInvoker)
        string desktopManifest = File.ReadAllText(Path.Combine(repoRoot, "src", "Nexcore.Desktop", "app.manifest"));
        Assert.Contains("version=\"6.0.4.0\" name=\"IGNITE.Desktop\"", desktopManifest, StringComparison.Ordinal);
        Assert.Contains("{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", desktopManifest, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("level=\"asInvoker\"", desktopManifest, StringComparison.Ordinal);

        string brokerManifest = File.ReadAllText(Path.Combine(repoRoot, "src", "Nexcore.AdminBroker", "app.manifest"));
        Assert.Contains("version=\"6.0.4.0\" name=\"IGNITE.AdminBroker\"", brokerManifest, StringComparison.Ordinal);
        Assert.Contains("{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", brokerManifest, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("level=\"asInvoker\"", brokerManifest, StringComparison.Ordinal);

        // 3. scripts/sign.ps1 must support Microsoft Artifact Signing (Trusted Signing) + BuildSignedInstaller stage
        string signScript = File.ReadAllText(Path.Combine(repoRoot, "scripts", "sign.ps1"));
        Assert.Contains("-ArtifactSigningMetadata", signScript, StringComparison.Ordinal);
        Assert.Contains("Azure.CodeSigning.Dlib.dll", signScript, StringComparison.Ordinal);
        Assert.Contains("http://timestamp.acs.microsoft.com", signScript, StringComparison.Ordinal);
        Assert.Contains("BuildSignedInstaller", signScript, StringComparison.Ordinal);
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
        throw new DirectoryNotFoundException("Could not locate Nexcore.sln.");
    }
}
