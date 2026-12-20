using System.Diagnostics;
using System.ComponentModel;
namespace Ignite.Reference.Contracts31;

public enum DriverState { Unknown, NotPresent, MissingDriver, NotConfigured, DeviceProblem, NoProblemReported }
public enum RemovalState { Unknown, Protected, Managed, ModifyOnly, Removable }
public sealed record PnpObservation(bool? Present, bool StatusValid, bool? HasProblem, uint? ProblemCode);
public sealed record ProcessPoint(int Pid, long? StartUtcTicks, long? CpuTicks);
public sealed record ProcessCounts(int TotalObserved, int CpuObserved, int IdleInWindow, int Unknown);
public sealed record Candidate(string Id, bool Eligible, bool Protected, bool ScopeMatches);
public sealed record PowerCapability(bool AcMains, bool OemPermits, bool Homologated, bool KnownLimits, bool NoConflict,
    bool MinSupports100, bool MaxSupports100, bool EppSupports0, bool JournalReady);
public static class Contracts
{
    public static DriverState Driver(PnpObservation input)
    {
        if (input.Present is false) return DriverState.NotPresent;
        if (input.Present is not true || !input.StatusValid || input.HasProblem is null) return DriverState.Unknown;
        if (input.HasProblem is false) return DriverState.NoProblemReported;
        return input.ProblemCode switch
        {
            28 => DriverState.MissingDriver,
            1 => DriverState.NotConfigured,
            null or 0 => DriverState.Unknown,
            _ => DriverState.DeviceProblem
        };
    }
    public static ProcessCounts ProcessWindow(IReadOnlyList<ProcessPoint> before, IReadOnlyList<ProcessPoint> after)
    {
        var prev = before.GroupBy(x => x.Pid).ToDictionary(g => g.Key, g => g.ToArray());
        if (after.Select(x => x.Pid).Distinct().Count() != after.Count) throw new ArgumentException("duplicate PID in snapshot");
        int active=0, idle=0, unknown=0;
        foreach (var a in after)
        {
            if (!prev.TryGetValue(a.Pid, out var group) || group.Length != 1 ||
                a.StartUtcTicks is null || a.CpuTicks is null || group[0].StartUtcTicks is null || group[0].CpuTicks is null ||
                a.StartUtcTicks != group[0].StartUtcTicks || a.CpuTicks.Value < group[0].CpuTicks.GetValueOrDefault())
                unknown++;
            else if (a.CpuTicks.Value > group[0].CpuTicks.GetValueOrDefault()) active++;
            else idle++;
        }
        return new ProcessCounts(after.Count,active,idle,unknown);
    }
    // Optional read-only probe, no system mutation; counts snapshots, not concurrent physical execution.
    public static IReadOnlyList<ProcessPoint> CaptureProcesses()
    {
        var result=new List<ProcessPoint>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                long? start=null,cpu=null;
                try { start=p.StartTime.ToUniversalTime().Ticks; cpu=p.TotalProcessorTime.Ticks; }
                catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { }
                result.Add(new ProcessPoint(p.Id,start,cpu));
            }
        }
        return result;
    }
    public static IReadOnlyList<string> SelectAllEligible(IEnumerable<Candidate> items, IReadOnlySet<string> excluded)
    {
        var rows=items.ToArray();
        if (rows.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=rows.Length) throw new ArgumentException("duplicate identity");
        return rows.Where(x=>x.Eligible && !x.Protected && x.ScopeMatches && !excluded.Contains(x.Id))
            .Select(x=>x.Id).Order(StringComparer.Ordinal).ToArray();
    }
    public static RemovalState Removal(bool protectedComponent, bool managed, bool? officialRemoval, bool? modify)
    {
        if (protectedComponent) return RemovalState.Protected;
        if (managed) return RemovalState.Managed;
        if (officialRemoval is true) return RemovalState.Removable;
        if (officialRemoval is false && modify is true) return RemovalState.ModifyOnly;
        return RemovalState.Unknown;
    }
    // Preview only: does not call Power APIs, does not set boost or parking.
    public static IReadOnlyDictionary<string, uint>? MaximumAcPreview(PowerCapability c)
    {
        if (!c.AcMains || !c.OemPermits || !c.Homologated || !c.KnownLimits || !c.NoConflict ||
            !c.MinSupports100 || !c.MaxSupports100 || !c.EppSupports0 || !c.JournalReady) return null;
        return new Dictionary<string,uint>(StringComparer.Ordinal) {["PROCTHROTTLEMIN"]=100,["PROCTHROTTLEMAX"]=100,["PERFEPP"]=0};
    }
}
