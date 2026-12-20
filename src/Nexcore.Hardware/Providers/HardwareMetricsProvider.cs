using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Nexcore.Core.Contracts;
using Nexcore.Hardware.Native;

namespace Nexcore.Hardware.Providers;

public sealed record CpuMetricsSnapshot(
    Metric<double> UsagePercent,
    Metric<double> FrequencyMhz,
    Metric<double> TemperatureCelsius,
    int PhysicalCores,
    int LogicalProcessors,
    string ProcessorName,
    string ProviderNote,
    Metric<double>? UtilityPercent = null,
    Metric<double>? BaseFrequencyMhz = null);

public sealed record MemoryMetricsSnapshot(
    Metric<double> UsedGb,
    Metric<double> AvailableGb,
    Metric<double> TotalGb,
    Metric<double> CommitUsedGb,
    Metric<double> CommitLimitGb,
    Metric<double> SystemCacheGb,
    Metric<double> HardFaultsPerSec,
    Metric<double> UsagePercent,
    string PressureDiagnosis);

public sealed record GpuAdapterInfo(
    string Name,
    string DriverVersion,
    string Vendor,
    Metric<double> Utilization3DPercent,
    Metric<double> VideoEncodePercent,
    Metric<double> VideoDecodePercent,
    Metric<double> VramUsedGb,
    Metric<double> VramDedicatedTotalGb,
    Metric<double> TemperatureCelsius,
    string CapabilityNote);

public sealed record StorageVolumeInfo(
    string DriveLetter,
    string Label,
    string FileSystem,
    double TotalGb,
    double FreeGb,
    double UsedPercent,
    string HealthStatus,
    string MediaType);

public sealed class HardwareMetricsProvider : IDisposable
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;
    private DateTimeOffset _prevCpuSampleUtc;

    private readonly PerformanceCounter? _hardFaultsCounter;
    private readonly PerformanceCounter? _cpuFreqPercentCounter;
    private readonly double _baseClockMhz;
    private readonly string _cpuName;
    private readonly int _physicalCores;
    private readonly int _logicalProcessors;
    private readonly VendorSensorProbe _vendorProbe = new();
    public VendorGpuProbeResult? LastVendorGpuProbe { get; private set; }

    private List<(string Name, string Driver, double DedicatedVramGb, string Vendor)>? _cachedGpus;
    private readonly NativePdhGpuReader _pdhGpu = new();
    private readonly NativePdhDiskAndCpuReader _pdhDiskCpu = new();
    private PdhDiskAndCpuSample? _lastPdhDiskCpuSample;
    private bool _disposed;

    public HardwareMetricsProvider(SystemInventoryProvider inventoryProvider)
    {
        var inv = inventoryProvider.GetInventory();
        _cpuName = inv.CpuName;
        _physicalCores = inv.PhysicalCores;
        _logicalProcessors = inv.LogicalProcessors;
        _baseClockMhz = ReadBaseClockMhz();

        TryGetSystemTimes(out _prevIdle, out _prevKernel, out _prevUser);
        _hasCpuBaseline = true;
        _prevCpuSampleUtc = DateTimeOffset.UtcNow;

        try
        {
            _hardFaultsCounter = new PerformanceCounter("Memory", "Page Reads/sec", readOnly: true);
            _ = _hardFaultsCounter.NextValue();
        }
        catch { _hardFaultsCounter = null; }

        try
        {
            _cpuFreqPercentCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", readOnly: true);
            _ = _cpuFreqPercentCounter.NextValue();
        }
        catch { _cpuFreqPercentCounter = null; }
    }

    public void ResetPdhAfterPowerEvent() => _pdhDiskCpu.ResetAfterPowerEvent();

    public PdhDiskAndCpuSample SamplePhysicalDiskAndCpuPdh()
    {
        var sample = _pdhDiskCpu.Sample();
        _lastPdhDiskCpuSample = sample;
        return sample;
    }

    public CpuMetricsSnapshot SampleCpu(PdhDiskAndCpuSample? preSampledPdh = null)
    {
        var now = DateTimeOffset.UtcNow;
        var window = now - _prevCpuSampleUtc;
        if (window <= TimeSpan.Zero) window = TimeSpan.FromMilliseconds(100);

        var pdh = preSampledPdh ?? _lastPdhDiskCpuSample;
        Metric<double> usage = Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorTime");
        Metric<double> utility = pdh?.CpuUtilityPercent ?? Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorUtility");

        // Primary 5.5 source: PDH Processor Information(_Total) % Processor Time (AC199)
        if (pdh is not null && pdh.CpuProcessorTimePercent.HasValidValue)
        {
            usage = pdh.CpuProcessorTimePercent;
        }

        // Validated fallback: GetSystemTimes monotonic delta (always advance baseline cleanly)
        if (TryGetSystemTimes(out ulong idle, out ulong kernel, out ulong user))
        {
            if (!usage.HasValidValue && _hasCpuBaseline)
            {
                double? computed = Ignite55Contracts.ComputeCpuDelta(
                    new CpuTimeSample(_prevIdle, _prevKernel, _prevUser),
                    new CpuTimeSample(idle, kernel, user));
                if (computed.HasValue)
                {
                    usage = Metric<double>.Valid(Math.Round(computed.Value, 1), "%", window, "Win32.GetSystemTimes");
                }
            }

            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _prevCpuSampleUtc = now;
            _hasCpuBaseline = true;
        }

        // B07 fix: strictly separate static Registry BaseFrequencyMhz from live measured FrequencyMhz!
        // NEVER fall back to Registry.BaseClock and label it as measured/observed clock.
        Metric<double> baseFreq = _baseClockMhz > 0
            ? new Metric<double>(_baseClockMhz, "MHz", now, window, "Registry.BaseClock", MetricQuality.Estimated, "Frequência base nominal do Registro")
            : Metric<double>.Unavailable("MHz", "Registry.BaseClock");

        Metric<double> freq = Metric<double>.Unavailable("MHz", "PerfCounter.ProcessorPerformance", "Frequência medida indisponível (N/D); não substituída por clock base.");
        if (_baseClockMhz > 0 && _cpuFreqPercentCounter is not null)
        {
            try
            {
                float pct = _cpuFreqPercentCounter.NextValue();
                if (pct > 0 && float.IsFinite(pct))
                {
                    double mhz = _baseClockMhz * (pct / 100.0);
                    freq = Metric<double>.Valid(Math.Round(mhz, 0), "MHz", window, "PerfCounter.ProcessorPerformance");
                }
            }
            catch { /* keep Unavailable */ }
        }

        // Driver-free policy: NO WinRing0/PawnIO/LHM. CPU temperature stays N/D unless exposed by official sensor.
        var temp = Metric<double>.Unavailable("°C", "DriverFreePolicy", "Sem driver de kernel adicional; sensor indisponível = N/D.");

        return new CpuMetricsSnapshot(usage, freq, temp, _physicalCores, _logicalProcessors, _cpuName, "PDH / GetSystemTimes • Sem driver adicional", utility, baseFreq);
    }

    public MemoryMetricsSnapshot SampleMemory()
    {
        var mem = new Win32Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Win32Native.MEMORYSTATUSEX>() };
        bool hasGlobal = Win32Native.GlobalMemoryStatusEx(ref mem);
        bool hasPerf = Win32Native.GetPerformanceInfo(out var perf, (uint)Marshal.SizeOf<Win32Native.PERFORMANCE_INFORMATION>());

        const double GiB = 1024.0 * 1024.0 * 1024.0;
        var window = TimeSpan.FromSeconds(1);

        if (!hasGlobal)
        {
            return new MemoryMetricsSnapshot(
                Metric<double>.Unavailable("GB", "Win32.GlobalMemoryStatusEx"),
                Metric<double>.Unavailable("GB", "Win32.GlobalMemoryStatusEx"),
                Metric<double>.Unavailable("GB", "Win32.GlobalMemoryStatusEx"),
                Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo"),
                Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo"),
                Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo"),
                Metric<double>.Unavailable("/s", "PerfCounter"),
                Metric<double>.Unavailable("%", "Win32.GlobalMemoryStatusEx"),
                "Indisponível");
        }

        double totalGb = mem.ullTotalPhys / GiB;
        double availGb = mem.ullAvailPhys / GiB;
        double usedGb = Math.Max(0, totalGb - availGb);
        double usagePct = totalGb > 0 ? usedGb / totalGb * 100.0 : 0;

        Metric<double> commitUsed = Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo");
        Metric<double> commitLimit = Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo");
        Metric<double> cacheGb = Metric<double>.Unavailable("GB", "Win32.GetPerformanceInfo");

        if (hasPerf && perf.PageSize > 0)
        {
            double pageBytes = perf.PageSize;
            commitUsed = Metric<double>.Valid(Math.Round(perf.CommitTotal * pageBytes / GiB, 2), "GB", window, "Win32.GetPerformanceInfo");
            commitLimit = Metric<double>.Valid(Math.Round(perf.CommitLimit * pageBytes / GiB, 2), "GB", window, "Win32.GetPerformanceInfo");
            cacheGb = Metric<double>.Valid(Math.Round(perf.SystemCache * pageBytes / GiB, 2), "GB", window, "Win32.GetPerformanceInfo");
        }

        Metric<double> hardFaults = Metric<double>.Unavailable("/s", "PerfCounter.Memory");
        if (_hardFaultsCounter is not null)
        {
            try
            {
                float hf = _hardFaultsCounter.NextValue();
                if (float.IsFinite(hf) && hf >= 0)
                {
                    hardFaults = Metric<double>.Valid(Math.Round(hf, 1), "/s", window, "PerfCounter.Memory.PageReads");
                }
            }
            catch { /* unavailable */ }
        }

        // Evidence-based pressure diagnosis (AC05: standby cache is NOT treated as waste)
        double commitRatio = (commitUsed.HasValidValue && commitLimit.HasValidValue && commitLimit.Value > 0)
            ? commitUsed.Value / commitLimit.Value
            : 0;
        double hfVal = hardFaults.HasValidValue ? hardFaults.Value : 0;

        string diagnosis = (availGb < 1.5 && (hfVal > 20 || commitRatio > 0.85))
            ? "Pressão elevada (pouca RAM disponível + paginação ativa)"
            : (availGb < 3.0 || commitRatio > 0.78)
                ? "Pressão moderada (revisar aplicativos abertos pelo usuário)"
                : "Saudável (cache standby reaproveitável preservado)";

        return new MemoryMetricsSnapshot(
            Metric<double>.Valid(Math.Round(usedGb, 2), "GB", window, "Win32.GlobalMemoryStatusEx"),
            Metric<double>.Valid(Math.Round(availGb, 2), "GB", window, "Win32.GlobalMemoryStatusEx"),
            Metric<double>.Valid(Math.Round(totalGb, 2), "GB", window, "Win32.GlobalMemoryStatusEx"),
            commitUsed,
            commitLimit,
            cacheGb,
            hardFaults,
            Metric<double>.Valid(Math.Round(usagePct, 1), "%", window, "Win32.GlobalMemoryStatusEx"),
            diagnosis);
    }

    public IReadOnlyList<GpuAdapterInfo> SampleGpus()
    {
        EnsureGpuInventory();
        var (gpu3d, gpuEncode, gpuDecode, vramUsedGb) = SampleGpuPerformanceCounters();
        var results = new List<GpuAdapterInfo>();

        if (_cachedGpus is null || _cachedGpus.Count == 0)
        {
            results.Add(new GpuAdapterInfo(
                "Adaptador não identificado", "N/D", "Desconhecido",
                gpu3d, gpuEncode, gpuDecode, vramUsedGb,
                Metric<double>.Unavailable("GB", "WMI"),
                Metric<double>.Unavailable("°C", "DriverFreePolicy"),
                "Nenhum adaptador exposto via WMI; sensores N/D."));
            return results;
        }

        for (int i = 0; i < _cachedGpus.Count; i++)
        {
            var g = _cachedGpus[i];
            bool primary = i == 0;
            var totalVram = g.DedicatedVramGb > 0
                ? Metric<double>.Valid(Math.Round(g.DedicatedVramGb, 2), "GB", TimeSpan.Zero, "WMI/Registry.AdapterRAM")
                : Metric<double>.Unavailable("GB", "WMI");

            var gpuTemp = Metric<double>.Unavailable("°C", "DriverFreePolicy", "Sem sensor oficial exposto (N/D).");
            string capNote = "Somente leitura • Sem driver de kernel";
            if (primary)
            {
                var probe = _vendorProbe.ProbePrimaryGpu(g.Name);
                LastVendorGpuProbe = probe;
                if (probe.TemperatureC.HasValue)
                {
                    gpuTemp = Metric<double>.Valid(Math.Round(probe.TemperatureC.Value, 1), "°C", TimeSpan.FromSeconds(1), $"VendorAPI.{probe.RuntimeLibraryName}");
                }
                capNote = probe.CapabilityNote;
            }

            results.Add(new GpuAdapterInfo(
                g.Name,
                g.Driver,
                g.Vendor,
                primary ? gpu3d : Metric<double>.Unavailable("%", "PerfCounter.GPU"),
                primary ? gpuEncode : Metric<double>.Unavailable("%", "PerfCounter.GPU"),
                primary ? gpuDecode : Metric<double>.Unavailable("%", "PerfCounter.GPU"),
                primary ? vramUsedGb : Metric<double>.Unavailable("GB", "PerfCounter.GPU"),
                totalVram,
                gpuTemp,
                capNote));
        }

        return results;
    }

    public IReadOnlyList<StorageVolumeInfo> SampleStorage()
    {
        var list = new List<StorageVolumeInfo>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            {
                const double GiB = 1024.0 * 1024.0 * 1024.0;
                double total = drive.TotalSize / GiB;
                double free = drive.AvailableFreeSpace / GiB;
                double pct = total > 0 ? (total - free) / total * 100.0 : 0;

                list.Add(new StorageVolumeInfo(
                    drive.Name.TrimEnd('\\'),
                    string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Volume local" : drive.VolumeLabel,
                    drive.DriveFormat,
                    Math.Round(total, 1),
                    Math.Round(free, 1),
                    Math.Round(pct, 1),
                    "SMART N/D (leitura DriveInfo)",
                    drive.DriveType == DriveType.Fixed ? "Disco fixo" : "Removível"));
            }
        }
        catch { /* return partial */ }
        return list;
    }

    private void EnsureGpuInventory()
    {
        if (_cachedGpus is not null) return;
        _cachedGpus = [];
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, AdapterRAM, AdapterCompatibility FROM Win32_VideoController");
            foreach (ManagementBaseObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "GPU";
                string driver = obj["DriverVersion"]?.ToString()?.Trim() ?? "N/D";
                string vendor = obj["AdapterCompatibility"]?.ToString()?.Trim() ?? "Desconhecido";
                double vramGb = 0;
                if (obj["AdapterRAM"] is not null)
                {
                    ulong bytes = Convert.ToUInt64(obj["AdapterRAM"]);
                    // Win32_VideoController caps AdapterRAM at 4 GiB (uint32); check registry qwMemorySize if 4 GiB
                    vramGb = bytes / (1024.0 * 1024.0 * 1024.0);
                }

                double regVram = TryReadGpuMemoryFromRegistry(name);
                if (regVram > vramGb) vramGb = regVram;

                _cachedGpus.Add((name, driver, vramGb, vendor));
            }
        }
        catch
        {
            // Keep empty list -> graceful N/D
        }
    }

    private static double TryReadGpuMemoryFromRegistry(string gpuName)
    {
        try
        {
            using var cls = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return 0;
            foreach (string sub in cls.GetSubKeyNames())
            {
                if (sub.Length != 4 || !char.IsDigit(sub[0])) continue;
                using var sk = cls.OpenSubKey(sub);
                string? desc = sk?.GetValue("DriverDesc")?.ToString();
                if (desc is not null && desc.Contains(gpuName, StringComparison.OrdinalIgnoreCase))
                {
                    object? qw = sk?.GetValue("HardwareInformation.qwMemorySize");
                    if (qw is long l && l > 0) return l / (1024.0 * 1024.0 * 1024.0);
                    if (qw is byte[] b && b.Length >= 8) return BitConverter.ToUInt64(b, 0) / (1024.0 * 1024.0 * 1024.0);
                }
            }
        }
        catch { /* ignore */ }
        return 0;
    }

    private (Metric<double> Engine3D, Metric<double> Encode, Metric<double> Decode, Metric<double> VramUsedGb) SampleGpuPerformanceCounters()
    {
        var window = TimeSpan.FromSeconds(2);
        var (g3d, enc, dec, vram) = _pdhGpu.Sample();

        return (
            g3d.HasValue ? Metric<double>.Valid(g3d.Value, "%", window, "PDH.GpuEngine.3D") : Metric<double>.Unavailable("%", "PDH.GpuEngine.3D"),
            enc.HasValue ? Metric<double>.Valid(enc.Value, "%", window, "PDH.GpuEngine.VideoEncode") : Metric<double>.Unavailable("%", "PDH.GpuEngine.VideoEncode"),
            dec.HasValue ? Metric<double>.Valid(dec.Value, "%", window, "PDH.GpuEngine.VideoDecode") : Metric<double>.Unavailable("%", "PDH.GpuEngine.VideoDecode"),
            vram.HasValue ? Metric<double>.Valid(vram.Value, "GB", window, "PDH.GpuAdapterMemory") : Metric<double>.Unavailable("GB", "PDH.GpuAdapterMemory"));
    }

    private static double ReadBaseClockMhz()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            object? val = key?.GetValue("~MHz");
            if (val is int mhz && mhz > 0) return mhz;
        }
        catch { /* ignore */ }
        return 0;
    }

    private static bool TryGetSystemTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        if (Win32Native.GetSystemTimes(out var i, out var k, out var u))
        {
            idle = i.ToUInt64();
            kernel = k.ToUInt64();
            user = u.ToUInt64();
            return true;
        }
        idle = kernel = user = 0;
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pdhGpu.Dispose();
        _pdhDiskCpu.Dispose();
        _vendorProbe.Dispose();
        _hardFaultsCounter?.Dispose();
        _cpuFreqPercentCounter?.Dispose();
    }
}
