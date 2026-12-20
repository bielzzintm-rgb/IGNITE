using Nexcore.Core.Compatibility;
using Xunit;

namespace Nexcore.Tests.Unit;

/// <summary>
/// Comprehensive 18-profile OS, architecture, hardware, sensor-absence &amp; policy compatibility matrix suite
/// enforcing docs/05_COMPATIBILITY.md (AC01, AC21, AC27, AC58–AC61).
/// </summary>
public sealed class CompatibilityMatrixTests
{
    private static PlatformEnvironmentFacts BaseWin11Desktop() => new(
        OsCaption: "Microsoft Windows 11 Pro",
        OsEdition: "Professional",
        OsBuild: 26100,
        Architecture: "X64",
        IsServer: false,
        IsWine: false,
        IsVirtualMachine: false,
        IsWindowsSandbox: false,
        HasBattery: false,
        IsOnBattery: false,
        HvciEnabled: true,
        PolicyManaged: false,
        CpuName: "AMD Ryzen 5 5600X",
        CpuVendor: "AMD",
        PhysicalCores: 6,
        LogicalProcessors: 12,
        ProcessorGroupCount: 1,
        TotalRamGb: 16.0,
        GpuNames: ["AMD Radeon RX 6650 XT"],
        GpuVendors: ["AMD"],
        HasDiscreteGpu: true,
        HasThermalSensor: true,
        HasNvmeOrSsd: true,
        DpiScalePercent: 100,
        MonitorCount: 1);

    [Fact]
    public void Win11HomeProX64_DesktopAmdAndIntelHybrid_AreFullySupported_WithHvciPreserved()
    {
        var amd = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop());
        Assert.Equal(PlatformTier.Win11HomeProX64, amd.Tier);
        Assert.True(amd.IsWriteAllowedOnPlatform);
        Assert.Contains(amd.DegradationNotes, n => n.Contains("HVCI", StringComparison.OrdinalIgnoreCase));
        Assert.False(amd.Features.Single(f => f.FeatureId == "system.svchost").CanMutate);

        var intelHybrid = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            OsCaption = "Microsoft Windows 11 Home",
            OsEdition = "Core",
            OsBuild = 26200,
            CpuName = "Intel(R) Core(TM) i7-14700K",
            CpuVendor = "Intel",
            PhysicalCores = 20,
            LogicalProcessors = 28,
            GpuNames = ["Intel(R) UHD Graphics 770", "NVIDIA GeForce RTX 4070"],
            GpuVendors = ["Intel", "NVIDIA"],
            DpiScalePercent = 150,
            MonitorCount = 2
        });
        Assert.Equal(PlatformTier.Win11HomeProX64, intelHybrid.Tier);
        Assert.True(intelHybrid.IsWriteAllowedOnPlatform);
        Assert.Contains(intelHybrid.DegradationNotes, n => n.Contains("Múltiplas GPUs", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(intelHybrid.DegradationNotes, n => n.Contains("150%", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Win11Enterprise_WithGpoPolicy_RespectsManagedLocks()
    {
        var ent = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            OsCaption = "Microsoft Windows 11 Enterprise",
            OsEdition = "Enterprise",
            PolicyManaged = true
        });
        Assert.Equal(PlatformTier.Win11EnterpriseX64, ent.Tier);
        Assert.True(ent.IsWriteAllowedOnPlatform);
        Assert.Equal(FeatureGateStatus.BlockedByPolicy, ent.Features.Single(f => f.FeatureId == "cpu.boost").Status);
        Assert.Equal(FeatureGateStatus.BlockedByPolicy, ent.Features.Single(f => f.FeatureId == "cpu.parking").Status);
        Assert.Equal(FeatureGateStatus.BlockedByPolicy, ent.Features.Single(f => f.FeatureId == "debloat.services").Status);
    }

    [Fact]
    public void Win10LtscEnterprise_IsSupportedP1_WhileWin10ConsumerIsReadOnlyUnsupported()
    {
        var ltsc = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            OsCaption = "Microsoft Windows 10 Enterprise LTSC 2021",
            OsEdition = "EnterpriseS",
            OsBuild = 19044
        });
        Assert.Equal(PlatformTier.Win10LtscEnterpriseX64, ltsc.Tier);
        Assert.True(ltsc.IsWriteAllowedOnPlatform);

        var consumer10 = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            OsCaption = "Microsoft Windows 10 Pro",
            OsEdition = "Professional",
            OsBuild = 19045
        });
        Assert.Equal(PlatformTier.Win10ConsumerUnsupported, consumer10.Tier);
        Assert.False(consumer10.IsWriteAllowedOnPlatform);
        Assert.All(consumer10.Features, feat => Assert.False(feat.CanMutate));
    }

    [Theory]
    [InlineData("Windows Server 2025", "ServerStandard", 26100, "X64", true, false, PlatformTier.WindowsServerUnsupported)]
    [InlineData("Windows Server 2022", "ServerDatacenter", 20348, "X64", true, false, PlatformTier.WindowsServerUnsupported)]
    [InlineData("Windows 11 Pro", "Professional", 26100, "X86", false, false, PlatformTier.X86Unsupported)]
    [InlineData("Wine 9.0", "Professional", 26100, "X64", false, true, PlatformTier.WineUnsupported)]
    [InlineData("Windows 11 ARM64", "Professional", 26100, "Arm64", false, false, PlatformTier.Win11Arm64)]
    [InlineData("Unknown OS", "Unknown", 0, "X64", false, false, PlatformTier.UnknownUnsupported)]
    [InlineData("Windows 8.1", "Professional", 9600, "X64", false, false, PlatformTier.UnknownUnsupported)]
    public void UnsupportedOrArm64Platforms_FailClosedAndNeverAllowWrites(
        string caption, string edition, int build, string arch, bool isServer, bool isWine, PlatformTier expectedTier)
    {
        var report = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            OsCaption = caption,
            OsEdition = edition,
            OsBuild = build,
            Architecture = arch,
            IsServer = isServer,
            IsWine = isWine
        });
        Assert.Equal(expectedTier, report.Tier);
        Assert.False(report.IsWriteAllowedOnPlatform);
        Assert.All(report.Features, feat => Assert.False(feat.CanMutate));
    }

    [Fact]
    public void NotebookOnBattery_BlocksAcPowerBoostParkingAndHibernateDisable()
    {
        var laptopBattery = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            HasBattery = true,
            IsOnBattery = true,
            CpuName = "Intel Core Ultra 7 155H",
            CpuVendor = "Intel",
            GpuNames = ["Intel Arc Graphics"],
            GpuVendors = ["Intel"]
        });

        Assert.True(laptopBattery.IsWriteAllowedOnPlatform);
        Assert.False(laptopBattery.Features.Single(f => f.FeatureId == "cpu.boost").CanMutate);
        Assert.False(laptopBattery.Features.Single(f => f.FeatureId == "cpu.parking").CanMutate);
        Assert.False(laptopBattery.Features.Single(f => f.FeatureId == "system.hibernate").CanMutate);
    }

    [Fact]
    public void WindowsSandboxAndVmWithoutSensors_DegradeGracefullyToNd_WithZeroBlockedStartup()
    {
        var sandbox = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            IsVirtualMachine = true,
            IsWindowsSandbox = true,
            GpuNames = ["Microsoft Basic Display Adapter"],
            GpuVendors = ["Virtual/Básica"],
            HasDiscreteGpu = false,
            HasThermalSensor = false,
            HasNvmeOrSsd = false,
            TotalRamGb = 4.0
        });

        Assert.Equal(PlatformTier.Win11HomeProX64, sandbox.Tier);
        Assert.Equal(FeatureGateStatus.DegradedGraceful, sandbox.Features.Single(f => f.FeatureId == "telemetry.sensors").Status);
        Assert.Equal(FeatureGateStatus.DegradedGraceful, sandbox.Features.Single(f => f.FeatureId == "gpu.telemetry").Status);
        Assert.Equal(FeatureGateStatus.DegradedGraceful, sandbox.Features.Single(f => f.FeatureId == "storage.smart").Status);
        Assert.Equal(FeatureGateStatus.ReadOnlyOnly, sandbox.Features.Single(f => f.FeatureId == "cpu.boost").Status);
        Assert.Equal(FeatureGateStatus.ReadOnlyOnly, sandbox.Features.Single(f => f.FeatureId == "system.hibernate").Status);
        Assert.Contains(sandbox.DegradationNotes, n => n.Contains("Windows Sandbox", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MultiGroupOver64LogicalCores_AndHddOnly_AndHighDpi200_AreHandledAccurately()
    {
        var workstation = PlatformCompatibilityEngine.Evaluate(BaseWin11Desktop() with
        {
            CpuName = "AMD Ryzen Threadripper PRO 7995WX",
            PhysicalCores = 96,
            LogicalProcessors = 192,
            ProcessorGroupCount = 4,
            TotalRamGb = 128.0,
            HasNvmeOrSsd = false, // HDD-only scenario
            DpiScalePercent = 200,
            MonitorCount = 3
        });

        Assert.Contains("Multi-grupo", workstation.Features.Single(f => f.FeatureId == "cpu.topology").StatusLabelPtBr);
        Assert.Equal(FeatureGateStatus.DegradedGraceful, workstation.Features.Single(f => f.FeatureId == "storage.smart").Status);
        Assert.Contains("200% DPI", workstation.Features.Single(f => f.FeatureId == "ui.dpi_viewport").StatusLabelPtBr);
    }
}
