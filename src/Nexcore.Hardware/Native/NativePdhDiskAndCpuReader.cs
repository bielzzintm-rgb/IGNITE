using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Nexcore.Core.Contracts;

namespace Nexcore.Hardware.Native;

public sealed record PhysicalDiskActivityInfo(
    string InstanceName,
    int? DiskNumber,
    IReadOnlyList<string> MappedDriveLetters,
    Metric<double> ActivePercent,
    Metric<double> IdlePercent);

public sealed record PdhDiskAndCpuSample(
    Metric<double> CpuProcessorTimePercent,
    Metric<double> CpuUtilityPercent,
    IReadOnlyList<PhysicalDiskActivityInfo> PhysicalDisks,
    Metric<double> PrimaryDiskActivePercent,
    bool IsWarming,
    DateTimeOffset SampledUtc);

/// <summary>
/// Persistent native PDH query using PdhAddEnglishCounterW (locale-independent on PT-BR and EN-US Windows)
/// plus IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS to separate physical disk activity (%) from volume occupancy (%) (AC198-AC202).
/// First delta sample is explicitly marked Warming (never fake 0%); out-of-range values return N/D.
/// </summary>
public sealed class NativePdhDiskAndCpuReader : IDisposable
{
    private const uint PdhFmtDouble = 0x00000200;
    private const uint PdhMoreData = 0x800007D2;
    private const uint ErrorSuccess = 0;
    private const uint PdhCStatusNewData = 1; // P1-7 fix: PDH_CSTATUS_NEW_DATA is valid data!
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct DISK_EXTENT
    {
        public uint DiskNumber;
        public long StartingOffset;
        public long ExtentLength;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string fullCounterPath, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        nint lpInBuffer,
        uint nInBufferSize,
        byte[] lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        nint lpOverlapped);

    private readonly object _sync = new();
    private nint _query;
    private nint _cpuTimeCounter;
    private nint _cpuUtilityCounter;
    private nint _diskIdleCounter;
    private bool _warmedUp;
    private DateTimeOffset _lastCollectUtc = DateTimeOffset.UtcNow;
    private Dictionary<int, List<string>> _diskToDrives = new();
    private DateTimeOffset _lastDriveMapUtc = DateTimeOffset.MinValue;
    private bool _disposed;

    public NativePdhDiskAndCpuReader()
    {
        InitializeQuery();
    }

    private void InitializeQuery()
    {
        if (PdhOpenQueryW(null, nint.Zero, out _query) != ErrorSuccess || _query == nint.Zero)
        {
            _query = nint.Zero;
            return;
        }

        if (PdhAddEnglishCounterW(_query, @"\Processor Information(_Total)\% Processor Time", nint.Zero, out _cpuTimeCounter) != ErrorSuccess)
            _cpuTimeCounter = nint.Zero;
        if (PdhAddEnglishCounterW(_query, @"\Processor Information(_Total)\% Processor Utility", nint.Zero, out _cpuUtilityCounter) != ErrorSuccess)
            _cpuUtilityCounter = nint.Zero;
        if (PdhAddEnglishCounterW(_query, @"\PhysicalDisk(*)\% Idle Time", nint.Zero, out _diskIdleCounter) != ErrorSuccess)
            _diskIdleCounter = nint.Zero;

        // Baseline first sample (warm-up)
        _ = PdhCollectQueryData(_query);
        _lastCollectUtc = DateTimeOffset.UtcNow;
        _warmedUp = false;
    }

    public void ResetAfterPowerEvent()
    {
        lock (_sync)
        {
            if (_disposed) return;
            CloseQueryUnsafe();
            InitializeQuery();
        }
    }

    public PdhDiskAndCpuSample Sample()
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            var window = now - _lastCollectUtc;
            if (window <= TimeSpan.Zero) window = TimeSpan.FromMilliseconds(100);

            if (_disposed || _query == nint.Zero)
            {
                return BuildUnavailable(now, warming: false);
            }

            if ((now - _lastDriveMapUtc).TotalSeconds >= 60 || _diskToDrives.Count == 0)
            {
                _diskToDrives = BuildVolumeToPhysicalDiskMap();
                _lastDriveMapUtc = now;
            }

            uint status = PdhCollectQueryData(_query);
            _lastCollectUtc = now;

            if (status != ErrorSuccess)
            {
                return BuildUnavailable(now, warming: false);
            }

            if (!_warmedUp)
            {
                _warmedUp = true;
                return BuildUnavailable(now, warming: true);
            }

            // CPU % Processor Time (P1-7 fix: accept both PDH_CSTATUS_VALID_DATA=0 and PDH_CSTATUS_NEW_DATA=1)
            var cpuTime = Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorTime");
            if (_cpuTimeCounter != nint.Zero
                && PdhGetFormattedCounterValue(_cpuTimeCounter, PdhFmtDouble, out _, out var cpuVal) == ErrorSuccess
                && cpuVal.CStatus is ErrorSuccess or PdhCStatusNewData
                && double.IsFinite(cpuVal.DoubleValue)
                && cpuVal.DoubleValue >= 0 && cpuVal.DoubleValue <= 100.5)
            {
                cpuTime = Metric<double>.Valid(Math.Round(Math.Clamp(cpuVal.DoubleValue, 0, 100), 1), "%", window, "PDH.ProcessorInformation.ProcessorTime");
            }

            // CPU % Processor Utility (distinct metric per AC199)
            var cpuUtil = Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorUtility");
            if (_cpuUtilityCounter != nint.Zero
                && PdhGetFormattedCounterValue(_cpuUtilityCounter, PdhFmtDouble, out _, out var utilVal) == ErrorSuccess
                && utilVal.CStatus is ErrorSuccess or PdhCStatusNewData
                && double.IsFinite(utilVal.DoubleValue)
                && utilVal.DoubleValue >= 0 && utilVal.DoubleValue <= 250)
            {
                cpuUtil = Metric<double>.Valid(Math.Round(utilVal.DoubleValue, 1), "%", window, "PDH.ProcessorInformation.ProcessorUtility");
            }

            // PhysicalDisk(*) % Idle Time -> Active = 100 - Idle
            var disks = ReadPhysicalDisks(window);
            var primaryDisk = SelectPrimaryDiskActivity(disks, window);

            return new PdhDiskAndCpuSample(cpuTime, cpuUtil, disks, primaryDisk, IsWarming: false, now);
        }
    }

    private List<PhysicalDiskActivityInfo> ReadPhysicalDisks(TimeSpan window)
    {
        var results = new List<PhysicalDiskActivityInfo>();
        if (_diskIdleCounter == nint.Zero)
            return results;

        uint bufSize = 0;
        uint rc = PdhGetFormattedCounterArrayW(_diskIdleCounter, PdhFmtDouble, ref bufSize, out uint count, nint.Zero);
        if (rc != PdhMoreData || bufSize == 0)
            return results;

        nint buffer = Marshal.AllocHGlobal((int)bufSize);
        try
        {
            rc = PdhGetFormattedCounterArrayW(_diskIdleCounter, PdhFmtDouble, ref bufSize, out count, buffer);
            if (rc != ErrorSuccess || count == 0)
                return results;

            int stride = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(buffer + (i * stride));
                string? name = Marshal.PtrToStringUni(item.SzName);
                if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "_Total", StringComparison.OrdinalIgnoreCase))
                    continue;

                // P1-7 fix: accept VALID_DATA/NEW_DATA and pass UNCLAMPED value to ComputeDiskActivePercent so out-of-range -> N/D
                double? idleRaw = item.FmtValue.CStatus is ErrorSuccess or PdhCStatusNewData && double.IsFinite(item.FmtValue.DoubleValue)
                    ? item.FmtValue.DoubleValue
                    : null;
                double? activePct = Ignite55Contracts.ComputeDiskActivePercent(idleRaw);

                int? diskNum = ParseDiskNumber(name);
                IReadOnlyList<string> mapped = diskNum.HasValue && _diskToDrives.TryGetValue(diskNum.Value, out var letters)
                    ? letters
                    : ExtractDriveLettersFromInstanceName(name);

                results.Add(new PhysicalDiskActivityInfo(
                    name,
                    diskNum,
                    mapped,
                    activePct.HasValue
                        ? Metric<double>.Valid(activePct.Value, "%", window, $"PDH.PhysicalDisk({name}).Active")
                        : Metric<double>.Unavailable("%", $"PDH.PhysicalDisk({name}).Active"),
                    idleRaw.HasValue
                        ? Metric<double>.Valid(Math.Round(idleRaw.Value, 1), "%", window, $"PDH.PhysicalDisk({name}).Idle")
                        : Metric<double>.Unavailable("%", $"PDH.PhysicalDisk({name}).Idle")));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return results.OrderBy(d => d.DiskNumber ?? int.MaxValue).ToList();
    }

    private static Metric<double> SelectPrimaryDiskActivity(List<PhysicalDiskActivityInfo> disks, TimeSpan window)
    {
        if (disks.Count == 0)
            return Metric<double>.Unavailable("%", "PDH.PhysicalDisk");

        // Prefer physical disk hosting OS volume (C:), otherwise first valid disk
        string sysDrive = (Environment.SystemDirectory.Length >= 2 ? Environment.SystemDirectory[..2] : "C:").ToUpperInvariant();
        var osDisk = disks.FirstOrDefault(d => d.MappedDriveLetters.Any(l => string.Equals(l, sysDrive, StringComparison.OrdinalIgnoreCase)) && d.ActivePercent.HasValidValue);
        if (osDisk is not null)
            return osDisk.ActivePercent;

        var firstValid = disks.FirstOrDefault(d => d.ActivePercent.HasValidValue);
        return firstValid?.ActivePercent ?? Metric<double>.Unavailable("%", "PDH.PhysicalDisk", $"Sem amostra válida ({window.TotalMilliseconds:F0} ms)");
    }

    private static int? ParseDiskNumber(string instanceName)
    {
        int spaceIdx = instanceName.IndexOf(' ');
        string token = spaceIdx > 0 ? instanceName[..spaceIdx] : instanceName;
        return int.TryParse(token, out int n) ? n : null;
    }

    private static List<string> ExtractDriveLettersFromInstanceName(string instanceName)
    {
        var list = new List<string>();
        foreach (string part in instanceName.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length == 2 && char.IsLetter(part[0]) && part[1] == ':')
                list.Add(part.ToUpperInvariant());
        }
        return list;
    }

    /// <summary>
    /// Maps logical volume letters (C:, D:, ...) to physical disk numbers via IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS (AC202).
    /// </summary>
    public static Dictionary<int, List<string>> BuildVolumeToPhysicalDiskMap()
    {
        var map = new Dictionary<int, List<string>>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable))
            {
                string letter = drive.Name.TrimEnd('\\').ToUpperInvariant();
                if (letter.Length != 2 || letter[1] != ':') continue;

                using var handle = CreateFileW($@"\\.\{letter}", 0, FileShareReadWrite, nint.Zero, OpenExisting, 0, nint.Zero);
                if (handle.IsInvalid) continue;

                byte[] buffer = new byte[1024];
                if (!DeviceIoControl(handle, IoctlVolumeGetVolumeDiskExtents, nint.Zero, 0, buffer, (uint)buffer.Length, out uint bytesReturned, nint.Zero))
                    continue;

                if (bytesReturned < 8) continue;
                uint extentCount = BitConverter.ToUInt32(buffer, 0);
                // VOLUME_DISK_EXTENTS has 4-byte NumberOfDiskExtents + 4-byte padding on 64-bit before DISK_EXTENT[0]
                int offset = 8;
                int extentSize = Marshal.SizeOf<DISK_EXTENT>();
                for (uint i = 0; i < extentCount && offset + extentSize <= bytesReturned; i++)
                {
                    int diskNum = (int)BitConverter.ToUInt32(buffer, offset);
                    if (!map.TryGetValue(diskNum, out var list))
                    {
                        list = [];
                        map[diskNum] = list;
                    }
                    if (!list.Contains(letter, StringComparer.OrdinalIgnoreCase))
                        list.Add(letter);
                    offset += extentSize;
                }
            }
        }
        catch
        {
            // Graceful fallback to PDH instance name parsing
        }
        return map;
    }

    private static PdhDiskAndCpuSample BuildUnavailable(DateTimeOffset now, bool warming)
    {
        string note = warming ? "Aquecendo amostra delta inicial (warming)…" : "PDH indisponível (N/D).";
        return new PdhDiskAndCpuSample(
            Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorTime", note),
            Metric<double>.Unavailable("%", "PDH.ProcessorInformation.ProcessorUtility", note),
            Array.Empty<PhysicalDiskActivityInfo>(),
            Metric<double>.Unavailable("%", "PDH.PhysicalDisk", note),
            warming,
            now);
    }

    private void CloseQueryUnsafe()
    {
        if (_query != nint.Zero)
        {
            _ = PdhCloseQuery(_query);
            _query = nint.Zero;
            _cpuTimeCounter = nint.Zero;
            _cpuUtilityCounter = nint.Zero;
            _diskIdleCounter = nint.Zero;
        }
    }

    ~NativePdhDiskAndCpuReader() => CloseQueryUnsafe();

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            CloseQueryUnsafe();
        }
        GC.SuppressFinalize(this);
    }
}
