using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Nexcore.Hardware.Native;

public sealed record VendorGpuProbeResult(
    string Vendor,
    bool OfficialRuntimeDetected,
    string RuntimeLibraryName,
    double? TemperatureC,
    double? GraphicsClockMhz,
    bool SupportsReadOnlySensors,
    bool SupportsOfficialTuningApi,
    string CapabilityNote,
    double? HotspotTemperatureC = null,
    double? MemoryClockMhz = null,
    double? BoardPowerWatts = null,
    int? FanRpm = null);

/// <summary>
/// Read-only, kernel-driver-free GPU sensor and vendor SDK capability probe (IGNITE 4.0/5.1 F03/F20/F21/F22).
/// Loads ONLY official signed vendor user-mode libraries from System32 using LOAD_LIBRARY_SEARCH_SYSTEM32
/// to prevent DLL hijacking. Never bundles third-party DLLs and never loads WinRing0/PawnIO.
/// Supports:
/// - AMD RDNA/RDNA2/RDNA3/RDNA4 (RX 5000/6000/7000/9000) via ADL2 Overdrive 8 PMLog (ADL2_New_QueryPMLogData_Get)
///   reading Edge Temp, Hotspot Temp, GFX Clock, Memory Clock, Fan RPM, and Board Power!
/// - AMD Legacy Polaris/Vega via ADL2 OverdriveN fallback (ADL2_OverdriveN_Temperature_Get).
/// - NVIDIA GeForce/RTX via NVML (nvml.dll).
/// - Intel Arc/iGPU runtime capability check via ControlLib.dll.
/// Falls back honestly to N/D when vendor API is unavailable.
/// </summary>
public sealed class VendorSensorProbe : IDisposable
{
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;
    private const int NVML_TEMPERATURE_GPU = 0;
    private const int NVML_CLOCK_GRAPHICS = 0;
    private const int NVML_CLOCK_MEM = 2;

    // Empirically verified AMD ADL2 Overdrive 8 PMLog sensor indices (ADL_PMLOG_SENSORS enum in adl_defines.h)
    private const int ADL_PMLOG_CLK_GFXCLK = 1;
    private const int ADL_PMLOG_CLK_MEMCLK = 2;
    private const int ADL_PMLOG_TEMPERATURE_EDGE = 8;
    private const int ADL_PMLOG_FAN_RPM = 14;
    private const int ADL_PMLOG_ASIC_POWER = 23;
    private const int ADL_PMLOG_TEMPERATURE_HOTSPOT = 27;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string lpLibFileName, nint hFile, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern nint GetProcAddress(nint hModule, [MarshalAs(UnmanagedType.LPStr)] string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(nint hModule);

    // NVML delegates
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitV2Delegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexV2Delegate(uint index, out nint device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetTemperatureDelegate(nint device, int sensorType, out uint temp);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetClockInfoDelegate(nint device, int clockType, out uint clockMhz);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetPowerUsageDelegate(nint device, out uint milliWatts);

    // AMD ADL2 delegates (user-mode official Radeon driver DLL atiadlxx.dll)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint AdlMainMallocCallback(int size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2MainControlCreateDelegate(AdlMainMallocCallback callback, int enumConnectedAdapters, out nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2MainControlDestroyDelegate(nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2AdapterNumberOfAdaptersGetDelegate(nint context, out int numAdapters);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2NewQueryPmLogDataGetDelegate(nint context, int adapterIndex, ref AdlPmLogDataOutput data);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2OverdriveNTemperatureGetDelegate(nint context, int adapterIndex, int tempType, out int milliCelsius);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Adl2OverdriveNPerformanceStatusGetDelegate(nint context, int adapterIndex, out AdlDNPerformanceStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdlSingleSensorData
    {
        public int Supported;
        public int Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdlPmLogDataOutput
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public AdlSingleSensorData[] Sensors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdlDNPerformanceStatus
    {
        public int CoreClock;            // in 10 kHz units (divide by 100 for MHz)
        public int MemoryClock;
        public int DcefClock;
        public int GfxClock;
        public int UvdClock;
        public int VceClock;
        public int GpuActivityPercent;
        public int CurrentCorePerformanceLevel;
        public int CurrentMemoryPerformanceLevel;
        public int CurrentDcefPerformanceLevel;
        public int CurrentGfxPerformanceLevel;
        public int PcieBandwidth;
        public int PcieLanes;
    }

    private readonly object _sync = new();
    private nint _nvmlHandle;
    private bool _nvmlInitialized;
    private nint _adlHandle;
    private nint _adlContext;
    private AdlMainMallocCallback? _adlAllocPin;
    private readonly ConcurrentBag<nint> _adlAllocations = [];
    private Adl2AdapterNumberOfAdaptersGetDelegate? _adlNumFn;
    private Adl2NewQueryPmLogDataGetDelegate? _adlPmLogFn;
    private Adl2OverdriveNTemperatureGetDelegate? _adlOdnTempFn;
    private Adl2OverdriveNPerformanceStatusGetDelegate? _adlOdnPerfFn;
    private bool _amdAdlxPresent;
    private bool _intelIgclPresent;
    private bool _probed;
    private bool _disposed;

    public VendorGpuProbeResult ProbePrimaryGpu(string? adapterDescription = null)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return new VendorGpuProbeResult("Desconhecido", false, "N/D", null, null, false, false, "Probe encerrado.");
            }

            EnsureInitializedLocked();

            string desc = adapterDescription ?? string.Empty;
            bool hintNvidia = desc.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || desc.Contains("GeForce", StringComparison.OrdinalIgnoreCase);
            bool hintAmd = desc.Contains("AMD", StringComparison.OrdinalIgnoreCase) || desc.Contains("Radeon", StringComparison.OrdinalIgnoreCase);
            bool hintIntel = desc.Contains("Intel", StringComparison.OrdinalIgnoreCase);

            if ((hintNvidia || (!hintAmd && !hintIntel)) && _nvmlInitialized)
            {
                var nv = ReadNvmlLocked();
                if (nv is not null) return nv;
            }

            if ((hintAmd || (!hintNvidia && !hintIntel)) && (_adlContext != nint.Zero || _amdAdlxPresent))
            {
                var amd = ReadAmdAdlLocked();
                if (amd is not null) return amd;
            }

            if (hintIntel && _intelIgclPresent)
            {
                return new VendorGpuProbeResult(
                    "Intel", true, "ControlLib.dll", null, null,
                    SupportsReadOnlySensors: false,
                    SupportsOfficialTuningApi: true,
                    CapabilityNote: "Biblioteca oficial Intel ControlLib detectada; leitura de sensores condicionada ao suporte SKU/driver.");
            }

            string vendor = hintAmd ? "AMD" : hintNvidia ? "NVIDIA" : hintIntel ? "Intel" : "Genérico";
            return new VendorGpuProbeResult(
                vendor, false, "N/D", null, null,
                SupportsReadOnlySensors: false,
                SupportsOfficialTuningApi: false,
                CapabilityNote: "API oficial user-mode de sensores não disponível ou não suportada para este adaptador (sem driver de kernel).");
        }
    }

    private void EnsureInitializedLocked()
    {
        if (_probed) return;
        _probed = true;

        // 1. Check AMD ADLX official driver runtime presence (read-only capability check)
        nint adlx = LoadLibraryExW("amdadlx64.dll", nint.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (adlx != nint.Zero)
        {
            _amdAdlxPresent = true;
            FreeLibrary(adlx);
        }

        // 2. Try AMD ADL2 (atiadlxx.dll in System32 — official Radeon user-mode library)
        _adlHandle = LoadLibraryExW("atiadlxx.dll", nint.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (_adlHandle != nint.Zero)
        {
            try
            {
                nint createPtr = GetProcAddress(_adlHandle, "ADL2_Main_Control_Create");
                if (createPtr != nint.Zero)
                {
                    var create = Marshal.GetDelegateForFunctionPointer<Adl2MainControlCreateDelegate>(createPtr);
                    _adlAllocPin = size =>
                    {
                        nint ptr = Marshal.AllocHGlobal(Math.Max(1, size));
                        _adlAllocations.Add(ptr);
                        return ptr;
                    };
                    int rc = create(_adlAllocPin, 1, out _adlContext);
                    if (rc != 0)
                    {
                        _adlContext = nint.Zero;
                    }
                    else
                    {
                        // M-04 fix: resolve and cache native ADL2 delegates once at initialization
                        nint numPtr = GetProcAddress(_adlHandle, "ADL2_Adapter_NumberOfAdapters_Get");
                        if (numPtr != nint.Zero) _adlNumFn = Marshal.GetDelegateForFunctionPointer<Adl2AdapterNumberOfAdaptersGetDelegate>(numPtr);
                        nint pmPtr = GetProcAddress(_adlHandle, "ADL2_New_QueryPMLogData_Get");
                        if (pmPtr != nint.Zero) _adlPmLogFn = Marshal.GetDelegateForFunctionPointer<Adl2NewQueryPmLogDataGetDelegate>(pmPtr);
                        nint odnTempPtr = GetProcAddress(_adlHandle, "ADL2_OverdriveN_Temperature_Get");
                        if (odnTempPtr != nint.Zero) _adlOdnTempFn = Marshal.GetDelegateForFunctionPointer<Adl2OverdriveNTemperatureGetDelegate>(odnTempPtr);
                        nint odnPerfPtr = GetProcAddress(_adlHandle, "ADL2_OverdriveN_PerformanceStatus_Get");
                        if (odnPerfPtr != nint.Zero) _adlOdnPerfFn = Marshal.GetDelegateForFunctionPointer<Adl2OverdriveNPerformanceStatusGetDelegate>(odnPerfPtr);
                    }
                }
            }
            catch
            {
                _adlContext = nint.Zero;
            }
        }

        // 3. Try NVIDIA NVML (nvml.dll in System32)
        _nvmlHandle = LoadLibraryExW("nvml.dll", nint.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (_nvmlHandle != nint.Zero)
        {
            try
            {
                nint initPtr = GetProcAddress(_nvmlHandle, "nvmlInit_v2");
                if (initPtr != nint.Zero)
                {
                    var init = Marshal.GetDelegateForFunctionPointer<NvmlInitV2Delegate>(initPtr);
                    _nvmlInitialized = init() == 0;
                }
            }
            catch
            {
                _nvmlInitialized = false;
            }
        }

        // 4. Check Intel ControlLib presence
        nint igcl = LoadLibraryExW("ControlLib.dll", nint.Zero, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (igcl != nint.Zero)
        {
            _intelIgclPresent = true;
            FreeLibrary(igcl);
        }
    }

    private VendorGpuProbeResult? ReadNvmlLocked()
    {
        if (!_nvmlInitialized || _nvmlHandle == nint.Zero) return null;
        try
        {
            nint getHandlePtr = GetProcAddress(_nvmlHandle, "nvmlDeviceGetHandleByIndex_v2");
            nint getTempPtr = GetProcAddress(_nvmlHandle, "nvmlDeviceGetTemperature");
            nint getClkPtr = GetProcAddress(_nvmlHandle, "nvmlDeviceGetClockInfo");
            nint getPwrPtr = GetProcAddress(_nvmlHandle, "nvmlDeviceGetPowerUsage");
            if (getHandlePtr == nint.Zero) return null;

            var getHandle = Marshal.GetDelegateForFunctionPointer<NvmlDeviceGetHandleByIndexV2Delegate>(getHandlePtr);
            if (getHandle(0, out nint dev) != 0 || dev == nint.Zero) return null;

            double? tempC = null;
            if (getTempPtr != nint.Zero)
            {
                var getTemp = Marshal.GetDelegateForFunctionPointer<NvmlDeviceGetTemperatureDelegate>(getTempPtr);
                if (getTemp(dev, NVML_TEMPERATURE_GPU, out uint t) == 0 && t > 0 && t < 130) tempC = t;
            }

            double? clkMhz = null;
            double? memClkMhz = null;
            if (getClkPtr != nint.Zero)
            {
                var getClk = Marshal.GetDelegateForFunctionPointer<NvmlDeviceGetClockInfoDelegate>(getClkPtr);
                if (getClk(dev, NVML_CLOCK_GRAPHICS, out uint mhz) == 0 && mhz > 0 && mhz < 6000) clkMhz = mhz;
                if (getClk(dev, NVML_CLOCK_MEM, out uint memMhz) == 0 && memMhz > 0 && memMhz < 20000) memClkMhz = memMhz;
            }

            double? powerW = null;
            if (getPwrPtr != nint.Zero)
            {
                var getPwr = Marshal.GetDelegateForFunctionPointer<NvmlDeviceGetPowerUsageDelegate>(getPwrPtr);
                if (getPwr(dev, out uint mw) == 0 && mw > 0 && mw < 1500000) powerW = Math.Round(mw / 1000.0, 1);
            }

            return new VendorGpuProbeResult(
                "NVIDIA", true, "nvml.dll", tempC, clkMhz,
                SupportsReadOnlySensors: tempC.HasValue || clkMhz.HasValue,
                SupportsOfficialTuningApi: false,
                CapabilityNote: "NVML oficial user-mode ativo (somente leitura; sem driver de kernel).",
                HotspotTemperatureC: null,
                MemoryClockMhz: memClkMhz,
                BoardPowerWatts: powerW);
        }
        catch
        {
            return null;
        }
    }

    private VendorGpuProbeResult? ReadAmdAdlLocked()
    {
        double? tempC = null;
        double? hotspotC = null;
        double? clkMhz = null;
        double? memClkMhz = null;
        double? powerW = null;
        int? fanRpm = null;
        string modeUsed = string.Empty;

        if (_adlContext != nint.Zero && _adlHandle != nint.Zero)
        {
            try
            {
                int count = 0;
                if (_adlNumFn is not null) _ = _adlNumFn(_adlContext, out count);
                int maxCheck = Math.Clamp(count, 1, 16);

                // Path 1: Modern AMD RDNA/RDNA2/RDNA3/RDNA4 Overdrive 8 PMLog (atiadlxx.dll, cached delegate + ref Size)
                if (_adlPmLogFn is not null)
                {
                    int structSize = Marshal.SizeOf<AdlPmLogDataOutput>();
                    for (int idx = 0; idx < maxCheck; idx++)
                    {
                        var data = new AdlPmLogDataOutput { Size = structSize, Sensors = new AdlSingleSensorData[256] };
                        if (_adlPmLogFn(_adlContext, idx, ref data) != 0 || data.Sensors is null) continue;

                        double? edge = data.Sensors[ADL_PMLOG_TEMPERATURE_EDGE].Supported != 0 &&
                                       data.Sensors[ADL_PMLOG_TEMPERATURE_EDGE].Value is > 5 and < 130
                            ? data.Sensors[ADL_PMLOG_TEMPERATURE_EDGE].Value
                            : null;

                        double? hot = data.Sensors[ADL_PMLOG_TEMPERATURE_HOTSPOT].Supported != 0 &&
                                      data.Sensors[ADL_PMLOG_TEMPERATURE_HOTSPOT].Value is > 5 and < 135
                            ? data.Sensors[ADL_PMLOG_TEMPERATURE_HOTSPOT].Value
                            : null;

                        double? gfx = data.Sensors[ADL_PMLOG_CLK_GFXCLK].Supported != 0 &&
                                      data.Sensors[ADL_PMLOG_CLK_GFXCLK].Value is > 0 and < 6000
                            ? data.Sensors[ADL_PMLOG_CLK_GFXCLK].Value
                            : null;

                        double? mem = data.Sensors[ADL_PMLOG_CLK_MEMCLK].Supported != 0 &&
                                      data.Sensors[ADL_PMLOG_CLK_MEMCLK].Value is > 0 and < 10000
                            ? data.Sensors[ADL_PMLOG_CLK_MEMCLK].Value
                            : null;

                        int? fan = data.Sensors[ADL_PMLOG_FAN_RPM].Supported != 0 &&
                                   data.Sensors[ADL_PMLOG_FAN_RPM].Value is >= 0 and < 12000
                            ? data.Sensors[ADL_PMLOG_FAN_RPM].Value
                            : null;

                        double? pwr = data.Sensors[ADL_PMLOG_ASIC_POWER].Supported != 0 &&
                                      data.Sensors[ADL_PMLOG_ASIC_POWER].Value is > 0 and < 1000
                            ? data.Sensors[ADL_PMLOG_ASIC_POWER].Value
                            : null;

                        if (edge.HasValue || hot.HasValue || gfx.HasValue)
                        {
                            tempC = edge ?? hot;
                            hotspotC = hot;
                            clkMhz = gfx;
                            memClkMhz = mem;
                            fanRpm = fan;
                            powerW = pwr;
                            modeUsed = "Overdrive 8 PMLog";
                            break;
                        }
                    }
                }

                // Path 2: Legacy AMD Polaris/Vega OverdriveN fallback
                if (!tempC.HasValue && (_adlOdnTempFn is not null || _adlOdnPerfFn is not null))
                {
                    for (int idx = 0; idx < maxCheck; idx++)
                    {
                        double? idxTemp = null;
                        double? idxClk = null;

                        if (_adlOdnTempFn is not null &&
                            _adlOdnTempFn(_adlContext, idx, 1, out int milliC) == 0 &&
                            milliC > 5000 && milliC < 130000)
                        {
                            idxTemp = milliC / 1000.0;
                        }

                        if (_adlOdnPerfFn is not null &&
                            _adlOdnPerfFn(_adlContext, idx, out var status) == 0 &&
                            status.CoreClock > 1000 && status.CoreClock < 500000)
                        {
                            idxClk = status.CoreClock / 100.0;
                        }

                        if (idxTemp.HasValue || idxClk.HasValue)
                        {
                            tempC = idxTemp;
                            clkMhz = idxClk;
                            modeUsed = "OverdriveN";
                            break;
                        }
                    }
                }
            }
            catch
            {
                // Graceful fallback to N/D
            }
        }

        string lib = _amdAdlxPresent && _adlContext != nint.Zero
            ? "amdadlx64.dll + atiadlxx.dll"
            : _amdAdlxPresent ? "amdadlx64.dll" : "atiadlxx.dll";

        var extras = new List<string>();
        if (tempC.HasValue) extras.Add($"Edge {tempC.Value:F0}°C");
        if (hotspotC.HasValue) extras.Add($"Hotspot {hotspotC.Value:F0}°C");
        if (clkMhz.HasValue) extras.Add($"GFX {clkMhz.Value:F0} MHz");
        if (powerW.HasValue) extras.Add($"ASIC {powerW.Value:F0} W");

        string note = (tempC.HasValue || clkMhz.HasValue)
            ? $"AMD oficial ({lib} • {modeUsed}): {string.Join(" · ", extras)} (somente leitura, sem driver de kernel)."
            : $"Runtime oficial AMD ({lib}) detectado; sensores indisponíveis neste índice (exibido como N/D).";

        return new VendorGpuProbeResult(
            "AMD", true, lib, tempC, clkMhz,
            SupportsReadOnlySensors: tempC.HasValue || clkMhz.HasValue,
            SupportsOfficialTuningApi: _amdAdlxPresent,
            CapabilityNote: note,
            HotspotTemperatureC: hotspotC,
            MemoryClockMhz: memClkMhz,
            BoardPowerWatts: powerW,
            FanRpm: fanRpm);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;

            try
            {
                if (_nvmlInitialized && _nvmlHandle != nint.Zero)
                {
                    nint shutPtr = GetProcAddress(_nvmlHandle, "nvmlShutdown");
                    if (shutPtr != nint.Zero)
                    {
                        Marshal.GetDelegateForFunctionPointer<NvmlShutdownDelegate>(shutPtr)();
                    }
                }
            }
            catch { /* ignore */ }

            try
            {
                if (_adlContext != nint.Zero && _adlHandle != nint.Zero)
                {
                    nint destroyPtr = GetProcAddress(_adlHandle, "ADL2_Main_Control_Destroy");
                    if (destroyPtr != nint.Zero)
                    {
                        Marshal.GetDelegateForFunctionPointer<Adl2MainControlDestroyDelegate>(destroyPtr)(_adlContext);
                    }
                }
            }
            catch { /* ignore */ }

            if (_nvmlHandle != nint.Zero) { FreeLibrary(_nvmlHandle); _nvmlHandle = nint.Zero; }
            if (_adlHandle != nint.Zero) { FreeLibrary(_adlHandle); _adlHandle = nint.Zero; }
            while (_adlAllocations.TryTake(out nint ptr))
            {
                try { Marshal.FreeHGlobal(ptr); } catch { /* ignore */ }
            }
            _adlContext = nint.Zero;
            _nvmlInitialized = false;
        }
    }
}
