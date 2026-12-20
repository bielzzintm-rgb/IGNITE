using System.Numerics;
using System.Runtime.InteropServices;

namespace Nexcore.Hardware.Native;

public enum CpuParkState
{
    Unparked,
    Parked,
    Unknown
}

public sealed record LogicalCoreTile(
    int GlobalIndex,
    ushort Group,
    byte LogicalIndex,
    byte CoreIndex,
    uint CpuSetId,
    byte EfficiencyClass,
    CpuParkState ParkState)
{
    public string CodeLabel => $"L{GlobalIndex:D2}";
    public string ParkLabel => ParkState switch
    {
        CpuParkState.Unparked => "Livre",
        CpuParkState.Parked => "Park",
        _ => "N/D"
    };
}

public sealed record CpuTopologySnapshot(
    int PhysicalCores,
    int LogicalProcessors,
    int ProcessorGroups,
    bool HasSmt,
    bool IsHybridArchitecture,
    int UnparkedCount,
    int ParkedCount,
    int UnknownCount,
    bool CpuSetApiAvailable,
    string SourceName,
    IReadOnlyList<LogicalCoreTile> LogicalTiles,
    DateTimeOffset CapturedUtc);

/// <summary>
/// Read-only Win32 CPU topology and core parking reader (AC62, docs/22_CPU_PERFORMANCE.md).
/// Uses GetLogicalProcessorInformationEx for core topology and GetSystemCpuSetInformation for the OS Parked bit.
/// Never infers parking from CPU utilization; reports Unknown ("N/D") when the API is unavailable.
/// </summary>
public sealed class NativeCpuTopologyReader
{
    private const int RelationProcessorCore = 0;
    private const uint ErrorInsufficientBuffer = 122;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(
        int relationshipType,
        nint buffer,
        ref uint returnedLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemCpuSetInformation(
        nint information,
        uint bufferLength,
        out uint returnedLength,
        nint process,
        uint flags);

    public CpuTopologySnapshot ReadSnapshot()
    {
        var (physicalCores, logicalFromTopology, groups, hasSmt, isHybrid) = ReadCoreTopology();
        int totalLogical = logicalFromTopology > 0 ? logicalFromTopology : Math.Max(1, Environment.ProcessorCount);
        int finalPhysical = physicalCores > 0 ? physicalCores : Math.Max(1, totalLogical / 2);

        var cpuSets = ReadSystemCpuSets(out bool cpuSetAvailable);
        var tiles = new List<LogicalCoreTile>(totalLogical);

        if (cpuSetAvailable && cpuSets.Count > 0)
        {
            var ordered = cpuSets
                .OrderBy(c => c.Group)
                .ThenBy(c => c.LogicalIndex)
                .ToList();

            for (int i = 0; i < ordered.Count; i++)
            {
                var item = ordered[i];
                tiles.Add(new LogicalCoreTile(
                    i,
                    item.Group,
                    item.LogicalIndex,
                    item.CoreIndex,
                    item.Id,
                    item.EfficiencyClass,
                    item.Parked ? CpuParkState.Parked : CpuParkState.Unparked));
            }

            // Reconcile if topology reports more logical processors than CPU Sets returned
            for (int i = tiles.Count; i < totalLogical; i++)
            {
                tiles.Add(new LogicalCoreTile(i, 0, (byte)Math.Min(i, 255), (byte)Math.Min(i / 2, 255), 0, 0, CpuParkState.Unknown));
            }

            totalLogical = tiles.Count;
        }
        else
        {
            for (int i = 0; i < totalLogical; i++)
            {
                tiles.Add(new LogicalCoreTile(i, 0, (byte)Math.Min(i, 255), (byte)Math.Min(i / 2, 255), 0, 0, CpuParkState.Unknown));
            }
        }

        int unparked = tiles.Count(t => t.ParkState == CpuParkState.Unparked);
        int parked = tiles.Count(t => t.ParkState == CpuParkState.Parked);
        int unknown = tiles.Count(t => t.ParkState == CpuParkState.Unknown);

        return new CpuTopologySnapshot(
            finalPhysical,
            totalLogical,
            Math.Max(1, groups),
            hasSmt || totalLogical > finalPhysical,
            isHybrid,
            unparked,
            parked,
            unknown,
            cpuSetAvailable,
            cpuSetAvailable
                ? "Win32 GetLogicalProcessorInformationEx + GetSystemCpuSetInformation"
                : "Win32 GetLogicalProcessorInformationEx (CPU Set N/D)",
            tiles,
            DateTimeOffset.UtcNow);
    }

    private static (int PhysicalCores, int LogicalProcessors, int Groups, bool HasSmt, bool IsHybrid) ReadCoreTopology()
    {
        if (!Environment.Is64BitProcess)
        {
            return (0, Environment.ProcessorCount, 1, false, false);
        }

        uint requiredLength = 0;
        GetLogicalProcessorInformationEx(RelationProcessorCore, nint.Zero, ref requiredLength);
        if (requiredLength == 0 || requiredLength > 16 * 1024 * 1024 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
        {
            return (0, Environment.ProcessorCount, 1, false, false);
        }

        nint buffer = Marshal.AllocHGlobal((int)requiredLength);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref requiredLength))
            {
                return (0, Environment.ProcessorCount, 1, false, false);
            }

            int physicalCores = 0;
            int logicalTotal = 0;
            bool hasSmt = false;
            var groupSet = new HashSet<ushort>();
            var efficiencyClasses = new HashSet<byte>();

            int offset = 0;
            int totalBytes = (int)requiredLength;
            while (offset <= totalBytes - 32)
            {
                int relationship = Marshal.ReadInt32(buffer, offset);
                int size = Marshal.ReadInt32(buffer, offset + 4);
                if (size < 32 || size > totalBytes - offset) break;

                if (relationship == RelationProcessorCore)
                {
                    physicalCores++;
                    byte flags = Marshal.ReadByte(buffer, offset + 8);
                    byte effClass = Marshal.ReadByte(buffer, offset + 9);
                    ushort groupCount = (ushort)Marshal.ReadInt16(buffer, offset + 30);

                    if ((flags & 0x01) != 0) hasSmt = true;
                    efficiencyClasses.Add(effClass);

                    int groupOffset = offset + 32;
                    for (int g = 0; g < groupCount && groupOffset + 16 <= offset + size; g++)
                    {
                        ulong mask = (ulong)Marshal.ReadInt64(buffer, groupOffset);
                        ushort group = (ushort)Marshal.ReadInt16(buffer, groupOffset + 8);
                        groupSet.Add(group);
                        int coreLogicals = BitOperations.PopCount(mask);
                        logicalTotal += coreLogicals;
                        if (coreLogicals > 1) hasSmt = true;
                        groupOffset += 16;
                    }
                }

                offset += size;
            }

            return (physicalCores, logicalTotal, Math.Max(1, groupSet.Count), hasSmt, efficiencyClasses.Count > 1);
        }
        catch
        {
            return (0, Environment.ProcessorCount, 1, false, false);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private sealed record RawCpuSet(uint Id, ushort Group, byte LogicalIndex, byte CoreIndex, byte EfficiencyClass, bool Parked);

    private static List<RawCpuSet> ReadSystemCpuSets(out bool available)
    {
        available = false;
        var list = new List<RawCpuSet>();

        try
        {
            GetSystemCpuSetInformation(nint.Zero, 0, out uint requiredLength, nint.Zero, 0);
            if (requiredLength == 0 || requiredLength > 16 * 1024 * 1024 || Marshal.GetLastWin32Error() != ErrorInsufficientBuffer)
            {
                return list;
            }

            nint buffer = Marshal.AllocHGlobal((int)requiredLength);
            try
            {
                if (!GetSystemCpuSetInformation(buffer, requiredLength, out uint actualLength, nint.Zero, 0))
                {
                    return list;
                }

                int offset = 0;
                int totalBytes = (int)Math.Min(actualLength, requiredLength);
                while (offset <= totalBytes - 24)
                {
                    int size = Marshal.ReadInt32(buffer, offset);
                    int type = Marshal.ReadInt32(buffer, offset + 4);
                    if (size < 24 || size > totalBytes - offset) break;

                    if (type == 0) // CpuSetInformation
                    {
                        uint id = (uint)Marshal.ReadInt32(buffer, offset + 8);
                        ushort group = (ushort)Marshal.ReadInt16(buffer, offset + 12);
                        byte logicalIdx = Marshal.ReadByte(buffer, offset + 14);
                        byte coreIdx = Marshal.ReadByte(buffer, offset + 15);
                        byte effClass = Marshal.ReadByte(buffer, offset + 18);
                        byte allFlags = Marshal.ReadByte(buffer, offset + 19);
                        bool parked = (allFlags & 0x01) != 0;

                        list.Add(new RawCpuSet(id, group, logicalIdx, coreIdx, effClass, parked));
                    }

                    offset += size;
                }

                available = list.Count > 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            available = false;
        }

        return list;
    }
}
