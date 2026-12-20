using System.Runtime.InteropServices;

namespace Nexcore.Hardware.Native;

/// <summary>
/// Ultra-lightweight native Win32 PDH (Performance Data Helper) client for GPU Engine &amp; VRAM telemetry.
/// Eliminates the ~100 MB HKEY_PERFORMANCE_DATA allocation caused by .NET PerformanceCounterCategory.ReadCategory().
/// </summary>
internal sealed class NativePdhGpuReader : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public nint SzName;
        public PDH_FMT_COUNTERVALUE FmtValue;
    }

    [DllImport("pdh.dll")]
    private static extern uint PdhOpenQueryW(nint szDataSource, nuint dwUserData, out nint phQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint hQuery, string szFullCounterPath, nuint dwUserData, out nint phCounter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint hQuery);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(
        nint hCounter, uint dwFormat, ref uint lpdwBufferSize, ref uint lpdwItemCount, nint itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint hQuery);

    private nint _query;
    private nint _c3d;
    private nint _cEnc;
    private nint _cDec;
    private nint _cVram;
    private bool _primed;
    private bool _disposed;

    public NativePdhGpuReader()
    {
        try
        {
            if (PdhOpenQueryW(nint.Zero, 0, out _query) != 0)
            {
                _query = nint.Zero;
                return;
            }

            _ = PdhAddEnglishCounterW(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out _c3d);
            _ = PdhAddEnglishCounterW(_query, @"\GPU Engine(*engtype_VideoEncode)\Utilization Percentage", 0, out _cEnc);
            _ = PdhAddEnglishCounterW(_query, @"\GPU Engine(*engtype_VideoDecode)\Utilization Percentage", 0, out _cDec);
            _ = PdhAddEnglishCounterW(_query, @"\GPU Adapter Memory(*)\Dedicated Usage", 0, out _cVram);

            _ = PdhCollectQueryData(_query);
            _primed = true;
        }
        catch
        {
            Dispose();
        }
    }

    public (double? Gpu3D, double? Encode, double? Decode, double? VramGb) Sample()
    {
        if (_disposed || _query == nint.Zero) return (null, null, null, null);
        try
        {
            if (PdhCollectQueryData(_query) != 0) return (null, null, null, null);
            if (!_primed) { _primed = true; return (null, null, null, null); }

            double? d3d = ReadSum(_c3d, clampPercent: true);
            double? dEnc = ReadSum(_cEnc, clampPercent: true);
            double? dDec = ReadSum(_cDec, clampPercent: true);
            double? vramBytes = ReadMax(_cVram);
            double? vramGb = vramBytes.HasValue ? Math.Round(vramBytes.Value / (1024.0 * 1024.0 * 1024.0), 2) : null;
            return (d3d, dEnc, dDec, vramGb);
        }
        catch
        {
            return (null, null, null, null);
        }
    }

    private static double? ReadSum(nint counter, bool clampPercent)
    {
        var values = ReadArray(counter);
        if (values is null || values.Count == 0) return null;
        double sum = 0;
        foreach (double v in values)
        {
            if (double.IsFinite(v) && v >= 0) sum += v;
        }
        if (clampPercent) sum = Math.Clamp(sum, 0.0, 100.0);
        return Math.Round(sum, 1);
    }

    private static double? ReadMax(nint counter)
    {
        var values = ReadArray(counter);
        if (values is null || values.Count == 0) return null;
        double max = 0;
        foreach (double v in values)
        {
            if (double.IsFinite(v) && v > max) max = v;
        }
        return max;
    }

    private static List<double>? ReadArray(nint counter)
    {
        if (counter == nint.Zero) return null;
        uint bufSize = 0;
        uint itemCount = 0;
        uint status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufSize, ref itemCount, nint.Zero);
        if (status != PdhMoreData || bufSize == 0 || itemCount == 0) return null;

        nint buf = Marshal.AllocHGlobal((int)bufSize);
        try
        {
            status = PdhGetFormattedCounterArrayW(counter, PdhFmtDouble, ref bufSize, ref itemCount, buf);
            if (status != 0) return null;

            int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            var list = new List<double>((int)itemCount);
            for (int i = 0; i < itemCount; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buf + i * stride);
                if (item.FmtValue.CStatus == 0)
                {
                    list.Add(item.FmtValue.DoubleValue);
                }
            }
            return list;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_query != nint.Zero)
        {
            try { _ = PdhCloseQuery(_query); } catch { /* ignore */ }
            _query = nint.Zero;
        }
    }
}
