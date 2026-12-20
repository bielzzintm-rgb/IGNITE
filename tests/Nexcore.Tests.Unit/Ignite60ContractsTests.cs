using Nexcore.Core.Catalog;
using Nexcore.Core.Contracts;
using Nexcore.Windows.Services;
using Xunit;

namespace Nexcore.Tests.Unit;

public sealed class Ignite60ContractsTests
{
    [Fact]
    public void ServiceModel_RejectsDisabledToManual_AndAllowsValidAutomaticToManual()
    {
        var alreadyDisabled = new ServiceContractModel(
            Id: "Fax", Start: "Disabled", Desired: "Manual",
            Native: true, Known: true, Allowed: true, Homologated: true,
            DependencySafe: true, FeatureUnused: true, PolicyOk: true, Active: false);
        Assert.False(alreadyDisabled.IsEligible);

        var validAuto = alreadyDisabled with { Start = "Automatic" };
        Assert.True(validAuto.IsEligible);

        var protectedSvc = validAuto with { Allowed = false };
        Assert.False(protectedSvc.IsEligible);

        var activeSvc = validAuto with { Active = true };
        Assert.False(activeSvc.IsEligible);

        var nonNative = validAuto with { Native = false };
        Assert.False(nonNative.IsEligible);
    }

    [Fact]
    public void ServiceSelection_PreservesManualExclusions_AndRejectsProtectedItems()
    {
        var items = new[]
        {
            new ServiceContractModel("Spooler", "Automatic", "Manual", true, true, true, true, true, true, true, false),
            new ServiceContractModel("MapsBroker", "Automatic", "Manual", true, true, true, true, true, true, true, false),
            new ServiceContractModel("WinDefend", "Automatic", "Manual", true, true, false, false, true, true, true, true),
            new ServiceContractModel("Fax", "Disabled", "Manual", true, true, true, true, true, true, true, false)
        };

        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "MapsBroker" };
        var selected = Ignite60Contracts.ComputeServiceSelection(items, previous: [], excluded: excluded, selectAll: true);

        Assert.Contains("Spooler", selected);
        Assert.DoesNotContain("MapsBroker", selected); // manual exclusion preserved (AC216)
        Assert.DoesNotContain("WinDefend", selected);  // protected blocked
        Assert.DoesNotContain("Fax", selected);        // already disabled not altered to Manual (AC218)

        // Direct toggle on protected service must remain ignored
        var afterHack = Ignite60Contracts.ToggleServiceSelection(items, selected, "WinDefend", isChecked: true);
        Assert.DoesNotContain("WinDefend", afterHack);

        // User explicitly re-enabling MapsBroker works
        var afterManualCheck = Ignite60Contracts.ToggleServiceSelection(items, selected, "MapsBroker", isChecked: true);
        Assert.Contains("MapsBroker", afterManualCheck);
    }

    [Fact]
    public void CanApplyServiceMutation_EnforcesFrozenGeneration_Consent_AndR2Gate_AndCasRestore()
    {
        var manualSvc = new ServiceContractModel("Spooler", "Automatic", "Manual");
        var disableSvc = new ServiceContractModel("RetailDemo", "Automatic", "Disabled");
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Spooler", "RetailDemo" };

        Assert.True(Ignite60Contracts.CanApplyServiceMutation(manualSvc, selected, consent: true, planGeneration: 5, observedGeneration: 5));
        Assert.False(Ignite60Contracts.CanApplyServiceMutation(manualSvc, selected, consent: true, planGeneration: 5, observedGeneration: 6)); // stale generation
        Assert.False(Ignite60Contracts.CanApplyServiceMutation(manualSvc, selected, consent: false, planGeneration: 5, observedGeneration: 5)); // no consent

        // Disabled target requires explicit R2 consent
        Assert.False(Ignite60Contracts.CanApplyServiceMutation(disableSvc, selected, consent: true, planGeneration: 5, observedGeneration: 5, r2Consent: false));
        Assert.True(Ignite60Contracts.CanApplyServiceMutation(disableSvc, selected, consent: true, planGeneration: 5, observedGeneration: 5, r2Consent: true));

        // Compare-and-Swap restore preserves external drift
        Assert.Equal("Automatic", Ignite60Contracts.ComputeCasServiceRestore("Manual", "Manual", "Automatic"));
        Assert.Null(Ignite60Contracts.ComputeCasServiceRestore("Disabled", "Manual", "Automatic"));
    }

    [Fact]
    public void DriverProviderRoute_NeverFallsBackToWuaOnDefaultScan()
    {
        Assert.Equal("catalog_unavailable", Ignite60Contracts.ResolveDriverScanProvider("default", explicitRequest: false, feedConfigured: false, feedValid: false, wuaAvailable: true));
        Assert.Equal("ignite_catalog", Ignite60Contracts.ResolveDriverScanProvider("default", explicitRequest: false, feedConfigured: true, feedValid: true, wuaAvailable: true));
        Assert.Equal("blocked", Ignite60Contracts.ResolveDriverScanProvider("wua", explicitRequest: false, feedConfigured: false, feedValid: false, wuaAvailable: true));
        Assert.Equal("WUA", Ignite60Contracts.ResolveDriverScanProvider("wua", explicitRequest: true, feedConfigured: false, feedValid: false, wuaAvailable: true));
        Assert.Equal("local_import", Ignite60Contracts.ResolveDriverScanProvider("local", explicitRequest: true));
    }

    [Fact]
    public void FactoryCpuBoost_AndHibernateGate_EnforceAllInvariants()
    {
        // Rejects fixed GHz override and battery
        Assert.False(Ignite60Contracts.EvaluateFactoryBoostCandidate(true, true, true, true, true, onAc: true, frequencyRequest: 4.5));
        Assert.False(Ignite60Contracts.EvaluateFactoryBoostCandidate(true, true, true, true, true, onAc: false, frequencyRequest: null));
        Assert.True(Ignite60Contracts.EvaluateFactoryBoostCandidate(true, true, true, true, true, onAc: true, frequencyRequest: null));

        // Hibernate requires supported + restoreKnown + consent + policy + homologated + NOT automatic
        Assert.False(Ignite60Contracts.EvaluateHibernateGate(true, true, false, true, true, automatic: false));
        Assert.False(Ignite60Contracts.EvaluateHibernateGate(true, true, true, true, true, automatic: true));
        Assert.False(Ignite60Contracts.EvaluateHibernateGate(true, true, true, true, homologated: false, automatic: false));
        Assert.True(Ignite60Contracts.EvaluateHibernateGate(true, true, true, true, homologated: true, automatic: false));
    }

    [Fact]
    public void SvcHostWrite_IsAlwaysForbidden_AndHonestProgressAndViewportContractsHold()
    {
        Assert.False(Ignite60Contracts.IsSvcHostWriteAllowed(production: true));
        Assert.False(Ignite60Contracts.IsSvcHostWriteAllowed(production: false));

        Assert.Null(Ignite60Contracts.ComputeHonestProgress(done: 0, total: 0, verified: 0, terminal: false));
        Assert.Null(Ignite60Contracts.ComputeHonestProgress(done: 10, total: 10, verified: 10, terminal: false)); // not terminal yet
        Assert.Equal(50.0, Ignite60Contracts.ComputeHonestProgress(done: 5, total: 10, verified: 5, terminal: false));
        Assert.Equal(100.0, Ignite60Contracts.ComputeHonestProgress(done: 10, total: 10, verified: 10, terminal: true));

        Assert.Equal("stacked", Ignite60Contracts.ResolveViewportMode(800));
        Assert.Equal("stacked", Ignite60Contracts.ResolveViewportMode(900));
        Assert.Equal("compact", Ignite60Contracts.ResolveViewportMode(960));
        Assert.Equal("compact", Ignite60Contracts.ResolveViewportMode(1199));
        Assert.Equal("expanded", Ignite60Contracts.ResolveViewportMode(1200));
        Assert.Equal("expanded", Ignite60Contracts.ResolveViewportMode(1360));
    }

    [Fact]
    public void PlainLanguageCatalog_Loads30ServiceHints_AndOfficialCpuFactorySpecs()
    {
        string repoRoot = FindRepoRoot();
        var catalog = PlainLanguageAndHintsCatalog.LoadFromCatalogOrFallback(repoRoot);

        Assert.True(catalog.ServiceHints.Count >= 30, $"Expected >=30 service hints, got {catalog.ServiceHints.Count}");
        var spooler = catalog.GetServiceHint("Spooler");
        Assert.NotNull(spooler);
        Assert.False(string.IsNullOrWhiteSpace(spooler!.SimpleLabel));

        Assert.Equal("Na tomada", catalog.GetPlainTerm("CA", ""));
        Assert.Equal("Só consulta", catalog.FormatRiskLabel("R0"));
        Assert.Equal("Alteração reversível", catalog.FormatRiskLabel("R1"));
        Assert.Equal("Atenção: mudança importante", catalog.FormatRiskLabel("R2"));

        var ryzen5500 = NativeCpuBoostService.ResolveOfficialCpuFactorySpec("AMD Ryzen 5 5500");
        Assert.Equal(3.60, ryzen5500.BaseGhz);
        Assert.Equal(4.20, ryzen5500.FactoryMaxBoostGhz);

        var ryzen2600 = NativeCpuBoostService.ResolveOfficialCpuFactorySpec("AMD Ryzen 5 2600 Six-Core Processor");
        Assert.Equal(3.40, ryzen2600.BaseGhz);
        Assert.Equal(3.90, ryzen2600.FactoryMaxBoostGhz);

        var unknown = NativeCpuBoostService.ResolveOfficialCpuFactorySpec("Custom Unknown CPU 9999");
        Assert.Null(unknown.BaseGhz);
        Assert.Null(unknown.FactoryMaxBoostGhz);

        // P2-2 regression: word boundaries prevent suffixed SKUs from false-matching desktop clocks!
        Assert.False(NativeCpuBoostService.ResolveOfficialCpuFactorySpec("AMD Ryzen 5 5500U with Radeon Graphics").IsCatalogMatched);
        Assert.False(NativeCpuBoostService.ResolveOfficialCpuFactorySpec("AMD Ryzen 5 5600X3D 6-Core Processor").IsCatalogMatched);
        Assert.False(NativeCpuBoostService.ResolveOfficialCpuFactorySpec("Intel(R) Core(TM) i5-12400T").IsCatalogMatched);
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
