using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;
using Nexcore.Core.Compatibility;
using Nexcore.Core.Contracts;

namespace Nexcore.Hardware.Providers;

public sealed record SystemInventorySnapshot(
    string OsCaption,
    string OsEdition,
    string OsVersion,
    int OsBuild,
    string DisplayVersion,
    string Architecture,
    bool IsElevated,
    string UserSid,
    string CpuName,
    int PhysicalCores,
    int LogicalProcessors,
    double TotalRamGb,
    bool IsOnBattery,
    bool IsVirtualMachine,
    bool IsSupportedPlatform,
    string SupportReason,
    DateTimeOffset CapturedUtc,
    bool IsServer = false,
    bool IsWine = false,
    bool IsWindowsSandbox = false,
    bool HasBattery = false,
    bool HvciEnabled = false,
    int ProcessorGroupCount = 1,
    int DpiScalePercent = 100,
    int MonitorCount = 1,
    PlatformTier PlatformTier = PlatformTier.UnknownUnsupported);

public sealed class SystemInventoryProvider : ICapabilityProbe
{
    public string ProviderName => "Win32/Registry/CIM-ReadOnly";

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandleW(string lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint GetProcAddress(nint hModule, string procName);

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    private const int SmCMonitors = 80;

    private SystemInventorySnapshot? _cached;

    public Task<CapabilityResult> ProbeAsync(string featureId, CancellationToken cancellationToken = default)
    {
        var inv = GetInventory();
        var state = inv.IsSupportedPlatform ? CapabilityState.Supported : CapabilityState.Unsupported;
        return Task.FromResult(new CapabilityResult(
            featureId,
            state,
            inv.SupportReason,
            ProviderName,
            $"{inv.OsVersion} (Build {inv.OsBuild})",
            inv.Architecture,
            $"Edition={inv.OsEdition}; Server={inv.IsServer}; Wine={inv.IsWine}; Sandbox={inv.IsWindowsSandbox}; HVCI={inv.HvciEnabled}; Elevated={inv.IsElevated}; VM={inv.IsVirtualMachine}"));
    }

    public PlatformCompatibilityReport BuildCompatibilityReport(
        IReadOnlyList<GpuAdapterInfo>? gpus = null,
        bool hasThermalSensor = false,
        bool hasNvmeOrSsd = false,
        bool policyManaged = false)
    {
        var inv = GetInventory();
        var gpuNames = gpus is { Count: > 0 }
            ? gpus.Select(g => g.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList()
            : EnumerateGpuNamesFallback();

        var gpuVendors = gpuNames
            .Select(ClassifyGpuVendor)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool hasDiscrete = gpuVendors.Any(v => v is "NVIDIA" or "AMD")
            || gpuNames.Any(n => n.Contains("Arc", StringComparison.OrdinalIgnoreCase));

        var facts = new PlatformEnvironmentFacts(
            OsCaption: inv.OsCaption,
            OsEdition: inv.OsEdition,
            OsBuild: inv.OsBuild,
            Architecture: inv.Architecture,
            IsServer: inv.IsServer,
            IsWine: inv.IsWine,
            IsVirtualMachine: inv.IsVirtualMachine,
            IsWindowsSandbox: inv.IsWindowsSandbox,
            HasBattery: inv.HasBattery,
            IsOnBattery: inv.IsOnBattery,
            HvciEnabled: inv.HvciEnabled,
            PolicyManaged: policyManaged,
            CpuName: inv.CpuName,
            CpuVendor: ClassifyCpuVendor(inv.CpuName),
            PhysicalCores: inv.PhysicalCores,
            LogicalProcessors: inv.LogicalProcessors,
            ProcessorGroupCount: inv.ProcessorGroupCount,
            TotalRamGb: inv.TotalRamGb,
            GpuNames: gpuNames,
            GpuVendors: gpuVendors,
            HasDiscreteGpu: hasDiscrete,
            HasThermalSensor: hasThermalSensor,
            HasNvmeOrSsd: hasNvmeOrSsd,
            DpiScalePercent: inv.DpiScalePercent,
            MonitorCount: inv.MonitorCount);

        return PlatformCompatibilityEngine.Evaluate(facts);
    }

    public SystemInventorySnapshot GetInventory(bool forceRefresh = false)
    {
        if (_cached is not null && !forceRefresh) return _cached;

        string edition = "Unknown";
        string displayVersion = "N/D";
        string productName = Environment.OSVersion.VersionString;
        string installationType = "Client";
        int build = Environment.OSVersion.Version.Build;

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key is not null)
            {
                edition = key.GetValue("EditionID")?.ToString() ?? edition;
                displayVersion = key.GetValue("DisplayVersion")?.ToString() ?? displayVersion;
                productName = key.GetValue("ProductName")?.ToString() ?? productName;
                installationType = key.GetValue("InstallationType")?.ToString() ?? installationType;
                if (int.TryParse(key.GetValue("CurrentBuildNumber")?.ToString(), out int parsedBuild))
                {
                    build = parsedBuild;
                }
            }
        }
        catch
        {
            // Fail closed to Unknown
        }

        bool isServer = installationType.Contains("Server", StringComparison.OrdinalIgnoreCase)
            || productName.Contains("Server", StringComparison.OrdinalIgnoreCase)
            || edition.Contains("Server", StringComparison.OrdinalIgnoreCase);

        bool isWine = DetectWine();
        bool hvciEnabled = DetectHvciEnabled();
        bool isSandbox = string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase);

        bool isElevated = false;
        string userSid = "Unknown";
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            userSid = identity.User?.Value ?? "Unknown";
            var principal = new WindowsPrincipal(identity);
            isElevated = principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            // Keep safe defaults
        }

        string cpuName = "N/D";
        int physicalCores = 0;
        int logicalProcessors = Environment.ProcessorCount;
        int procGroups = 1;
        try { procGroups = Math.Max(1, (int)GetActiveProcessorGroupCount()); } catch { procGroups = 1; }

        string osCaption = build >= 22000 && !isServer && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase)
            ? productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase)
            : productName;
        bool isVm = isSandbox;
        double totalRamGb = 0;

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT Caption, ProductType FROM Win32_OperatingSystem");
            foreach (ManagementBaseObject obj in osSearcher.Get())
            {
                osCaption = obj["Caption"]?.ToString()?.Trim() ?? osCaption;
                if (obj["ProductType"] is not null && Convert.ToInt32(obj["ProductType"]) != 1)
                {
                    isServer = true;
                }
                break;
            }
        }
        catch { /* fallback to registry */ }

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementBaseObject obj in cpuSearcher.Get())
            {
                cpuName = obj["Name"]?.ToString()?.Trim() ?? cpuName;
                physicalCores += Convert.ToInt32(obj["NumberOfCores"] ?? 0);
            }
        }
        catch
        {
            try
            {
                using var regCpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                cpuName = regCpu?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? "N/D";
            }
            catch { cpuName = "N/D"; }
        }

        try
        {
            using var csSearcher = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementBaseObject obj in csSearcher.Get())
            {
                string mfg = obj["Manufacturer"]?.ToString() ?? string.Empty;
                string model = obj["Model"]?.ToString() ?? string.Empty;
                if (mfg.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                    || mfg.Contains("QEMU", StringComparison.OrdinalIgnoreCase)
                    || mfg.Contains("innotek", StringComparison.OrdinalIgnoreCase)
                    || mfg.Contains("Parallels", StringComparison.OrdinalIgnoreCase)
                    || mfg.Contains("Xen", StringComparison.OrdinalIgnoreCase)
                    || model.Contains("Virtual", StringComparison.OrdinalIgnoreCase)
                    || model.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase)
                    || model.Contains("KVM", StringComparison.OrdinalIgnoreCase))
                {
                    isVm = true;
                }
                if (obj["TotalPhysicalMemory"] is not null)
                {
                    totalRamGb = Convert.ToDouble(obj["TotalPhysicalMemory"]) / (1024.0 * 1024.0 * 1024.0);
                }
                break;
            }
        }
        catch { /* fallback */ }

        if (totalRamGb <= 0)
        {
            var memInfo = new Native.Win32Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.Win32Native.MEMORYSTATUSEX>() };
            if (Native.Win32Native.GlobalMemoryStatusEx(ref memInfo))
            {
                totalRamGb = memInfo.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
            }
        }

        // Fast Win32 GetSystemPowerStatus (zero WMI per tick, fail-closed battery check)
        bool hasBattery = false;
        bool onBattery = false;
        if (GetSystemPowerStatus(out var pwr))
        {
            hasBattery = pwr.BatteryFlag != 128 && pwr.BatteryFlag != 255;
            onBattery = hasBattery && pwr.ACLineStatus == 0;
        }

        int monitorCount = 1;
        int dpiScale = 100;
        try
        {
            monitorCount = Math.Max(1, GetSystemMetrics(SmCMonitors));
            uint dpi = GetDpiForSystem();
            if (dpi >= 96 && dpi <= 480)
                dpiScale = (int)Math.Round(dpi * 100.0 / 96.0);
        }
        catch { /* headless fallback */ }

        string arch = RuntimeInformation.OSArchitecture.ToString();
        var quickFacts = new PlatformEnvironmentFacts(
            osCaption, edition, build, arch, isServer, isWine, isVm, isSandbox,
            hasBattery, onBattery, hvciEnabled, PolicyManaged: false,
            cpuName, ClassifyCpuVendor(cpuName),
            physicalCores > 0 ? physicalCores : Math.Max(1, logicalProcessors / 2),
            logicalProcessors, procGroups, Math.Round(totalRamGb, 2),
            [], [], false, false, false, dpiScale, monitorCount);

        var tier = PlatformCompatibilityEngine.ClassifyPlatformTier(quickFacts);
        bool supported = tier is PlatformTier.Win11HomeProX64
            or PlatformTier.Win11EnterpriseX64
            or PlatformTier.Win10LtscEnterpriseX64;

        string reason = supported
            ? $"Plataforma suportada ({osCaption}, Build {build}, {arch}{(isSandbox ? ", Windows Sandbox" : isVm ? ", VM" : "")})."
            : $"Plataforma fora do escopo suportado ({tier}, {osCaption}, Build {build}, {arch}); escrita bloqueada.";

        _cached = new SystemInventorySnapshot(
            osCaption,
            edition,
            Environment.OSVersion.Version.ToString(),
            build,
            displayVersion,
            arch,
            isElevated,
            userSid,
            cpuName,
            physicalCores > 0 ? physicalCores : Math.Max(1, logicalProcessors / 2),
            logicalProcessors,
            Math.Round(totalRamGb, 2),
            onBattery,
            isVm,
            supported,
            reason,
            DateTimeOffset.UtcNow,
            isServer,
            isWine,
            isSandbox,
            hasBattery,
            hvciEnabled,
            procGroups,
            dpiScale,
            monitorCount,
            tier);

        return _cached;
    }

    private static bool DetectWine()
    {
        try
        {
            nint ntdll = GetModuleHandleW("ntdll.dll");
            return ntdll != nint.Zero && GetProcAddress(ntdll, "wine_get_version") != nint.Zero;
        }
        catch { return false; }
    }

    private static bool DetectHvciEnabled()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", writable: false);
            return k?.GetValue("Enabled") is int v && v == 1;
        }
        catch { return false; }
    }

    private static List<string> EnumerateGpuNamesFallback()
    {
        var names = new List<string>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementBaseObject obj in s.Get())
            {
                string? n = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
            }
        }
        catch { /* non-fatal */ }
        return names;
    }

    private static string ClassifyCpuVendor(string? name)
    {
        string n = name ?? "";
        if (n.Contains("AMD", StringComparison.OrdinalIgnoreCase) || n.Contains("Ryzen", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (n.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";
        if (n.Contains("Qualcomm", StringComparison.OrdinalIgnoreCase) || n.Contains("Snapdragon", StringComparison.OrdinalIgnoreCase)) return "ARM/Qualcomm";
        return "Desconhecido";
    }

    private static string ClassifyGpuVendor(string? name)
    {
        string n = name ?? "";
        if (n.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || n.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || n.Contains("RTX", StringComparison.OrdinalIgnoreCase)) return "NVIDIA";
        if (n.Contains("AMD", StringComparison.OrdinalIgnoreCase) || n.Contains("Radeon", StringComparison.OrdinalIgnoreCase)) return "AMD";
        if (n.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "Intel";
        if (n.Contains("Basic Display", StringComparison.OrdinalIgnoreCase) || n.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) || n.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) || n.Contains("VMware", StringComparison.OrdinalIgnoreCase)) return "Virtual/Básica";
        return "Genérica";
    }
}
