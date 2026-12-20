using System.Diagnostics;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Monitor;

public sealed record ProcessIdentity(int Pid, DateTime StartTimeUtc, string ProcessName);

public sealed record ProcessSample(
    int Pid,
    DateTime StartTimeUtc,
    string Name,
    double? CpuPercent,
    double? EquivalentCores,
    double WorkingSetMb,
    double PrivateBytesMb,
    int SessionId,
    bool IsProtected,
    bool HasMainWindow,
    string StatusTag)
{
    public string CpuDisplay => CpuPercent.HasValue
        ? $"{CpuPercent.Value:F1}% ({EquivalentCores ?? 0:F2}c)"
        : "N/D (1ª amostra)";
}

public sealed record DetectedWorkloadApp(
    string DisplayName,
    string Category,
    bool IsRunning,
    int ProcessCount,
    double CombinedRamMb);

public sealed record ProcessSweepResult(
    IReadOnlyList<ProcessSample> TopProcesses,
    ProcessWindowCounts WindowCounts,
    IReadOnlyList<string> ConflictingOptimizers,
    IReadOnlyList<DetectedWorkloadApp> LiveApps);

public sealed record GracefulCloseResult(
    bool Succeeded,
    string Message,
    bool RejectedPidReuse,
    bool RejectedProtected);

public sealed class ProcessMonitorProvider
{
    private readonly Dictionary<(int Pid, long StartTicks), (TimeSpan CpuTime, long SampleTimestamp)> _prevSamples = new();
    private IReadOnlyList<ProcessSnapshotPoint> _prevWindowSnapshot = [];
    private readonly object _sweepLock = new();
    private readonly int _logicalProcessors = Math.Max(1, Environment.ProcessorCount);

    private static readonly (string Label, string Category, string[] Exes)[] LiveWorkloadSpecs =
    [
        ("TikTok LIVE Studio", "Transmissão / Live", ["TikTok LIVE Studio", "TikTokLIVEStudio"]),
        ("OBS Studio", "Gravação / Live", ["obs64", "obs32", "Streamlabs OBS"]),
        ("Discord", "Comunicação / Voz", ["Discord", "DiscordPTB", "DiscordCanary"]),
        ("Navegadores (Chrome/Edge/Firefox/Brave)", "Navegação Web", ["chrome", "msedge", "firefox", "brave", "opera"])
    ];

    /// <summary>
    /// Single-pass process sweep collecting top processes, IGNITE 3.1 window counts (AC61),
    /// conflicting optimizers, and streaming/live workloads in one OS enumeration to minimize overhead.
    /// </summary>
    public ProcessSweepResult CaptureProcessSweep(int topCount = 60)
    {
        lock (_sweepLock)
        {
        long nowTs = Stopwatch.GetTimestamp();
        var currentKeys = new HashSet<(int, long)>();
        var list = new List<ProcessSample>(192);
        var currentPoints = new List<ProcessSnapshotPoint>(192);
        var seenPids = new HashSet<int>();
        var conflicting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var liveStats = new Dictionary<int, (int Count, double RamMb)>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                int pid = proc.Id;
                if (!seenPids.Add(pid)) continue;

                string name = proc.ProcessName;
                long? startTicks = null;
                long? cpuTicks = null;
                DateTime startUtc = DateTime.MinValue;
                TimeSpan totalCpu = TimeSpan.Zero;

                try
                {
                    startUtc = proc.StartTime.ToUniversalTime();
                    startTicks = startUtc.Ticks;
                }
                catch { /* protected or exited process -> null startTicks (honest Unknown) */ }

                try
                {
                    totalCpu = proc.TotalProcessorTime;
                    cpuTicks = totalCpu.Ticks;
                }
                catch { /* protected or exited process -> null cpuTicks (honest Unknown) */ }

                currentPoints.Add(new ProcessSnapshotPoint(pid, startTicks, cpuTicks));

                if (SafetyPolicy.KnownConflictingOptimizers.Contains(name))
                {
                    conflicting.Add(name);
                }

                double wsMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);

                for (int i = 0; i < LiveWorkloadSpecs.Length; i++)
                {
                    var exes = LiveWorkloadSpecs[i].Exes;
                    for (int j = 0; j < exes.Length; j++)
                    {
                        if (name.Equals(exes[j], StringComparison.OrdinalIgnoreCase))
                        {
                            liveStats.TryGetValue(i, out var cur);
                            liveStats[i] = (cur.Count + 1, cur.RamMb + wsMb);
                            break;
                        }
                    }
                }

                if (pid <= 4) continue;

                double privMb = Math.Round(proc.PrivateMemorySize64 / (1024.0 * 1024.0), 1);
                int sessionId = proc.SessionId;
                bool hasWindow = proc.MainWindowHandle != nint.Zero;
                bool isProtected = SafetyPolicy.IsProtectedProcess(name) || sessionId == 0;

                double? cpuPct = null;
                double? eqCores = null;
                var key = (pid, startUtc.Ticks);
                currentKeys.Add(key);

                if (startTicks.HasValue && cpuTicks.HasValue && _prevSamples.TryGetValue(key, out var prev))
                {
                    double elapsedMs = Stopwatch.GetElapsedTime(prev.SampleTimestamp, nowTs).TotalMilliseconds;
                    double deltaCpuMs = (totalCpu - prev.CpuTime).TotalMilliseconds;
                    if (elapsedMs > 50 && deltaCpuMs >= 0)
                    {
                        eqCores = Math.Round(deltaCpuMs / elapsedMs, 2);
                        cpuPct = Math.Round(Math.Clamp(deltaCpuMs / (elapsedMs * _logicalProcessors) * 100.0, 0.0, 100.0), 1);
                    }
                }

                if (startTicks.HasValue && cpuTicks.HasValue)
                {
                    _prevSamples[key] = (totalCpu, nowTs);
                }

                string tag = isProtected ? "Protegido" : (hasWindow ? "Aplicativo" : "Segundo plano");
                list.Add(new ProcessSample(pid, startUtc, name, cpuPct, eqCores, wsMb, privMb, sessionId, isProtected, hasWindow, tag));
            }
            catch
            {
                // Process exited or access denied during enumeration
            }
            finally
            {
                proc.Dispose();
            }
        }

        foreach (var staleKey in _prevSamples.Keys.Where(k => !currentKeys.Contains(k)).ToList())
        {
            _prevSamples.Remove(staleKey);
        }

        var windowCounts = IgnitePolicyContracts.CalculateProcessWindow(_prevWindowSnapshot, currentPoints);
        _prevWindowSnapshot = currentPoints;

        var topProcs = list
            .OrderByDescending(p => p.CpuPercent ?? -1)
            .ThenByDescending(p => p.WorkingSetMb)
            .Take(Math.Clamp(topCount, 1, 500))
            .ToList();

        var liveApps = new List<DetectedWorkloadApp>(LiveWorkloadSpecs.Length);
        for (int i = 0; i < LiveWorkloadSpecs.Length; i++)
        {
            var spec = LiveWorkloadSpecs[i];
            liveStats.TryGetValue(i, out var stat);
            liveApps.Add(new DetectedWorkloadApp(spec.Label, spec.Category, stat.Count > 0, stat.Count, Math.Round(stat.RamMb, 1)));
        }

        return new ProcessSweepResult(
            topProcs,
            windowCounts,
            conflicting.OrderBy(x => x).ToList(),
            liveApps);
        }
    }

    public IReadOnlyList<ProcessSample> SampleProcesses(int topCount = 60) =>
        CaptureProcessSweep(topCount).TopProcesses;

    public IReadOnlyList<string> DetectConflictingOptimizers() =>
        CaptureProcessSweep(10).ConflictingOptimizers;

    public IReadOnlyList<DetectedWorkloadApp> DetectStreamingAndConcurrentApps() =>
        CaptureProcessSweep(10).LiveApps;

    public GracefulCloseResult RequestGracefulClose(ProcessIdentity expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        if (expected.Pid == Environment.ProcessId)
        {
            return new GracefulCloseResult(false, "Não é permitido solicitar fechamento do próprio processo IGNITE.", false, true);
        }
        if (SafetyPolicy.IsProtectedProcess(expected.ProcessName))
        {
            return new GracefulCloseResult(false, $"Processo protegido '{expected.ProcessName}' não pode ser encerrado.", false, true);
        }

        try
        {
            using var proc = Process.GetProcessById(expected.Pid);
            if (!string.Equals(proc.ProcessName, expected.ProcessName, StringComparison.OrdinalIgnoreCase))
            {
                return new GracefulCloseResult(false, "PID reutilizado por outro processo; operação rejeitada com segurança.", true, false);
            }

            DateTime actualStart = proc.StartTime.ToUniversalTime();
            if (Math.Abs((actualStart - expected.StartTimeUtc).TotalSeconds) > 1.0)
            {
                return new GracefulCloseResult(false, "Identidade PID + hora de início não corresponde (PID reutilizado); operação abortada.", true, false);
            }

            if (proc.SessionId == 0)
            {
                return new GracefulCloseResult(false, "Processos da sessão de sistema (Session 0) são protegidos.", false, true);
            }

            if (proc.MainWindowHandle == nint.Zero)
            {
                return new GracefulCloseResult(false, "Processo não possui janela principal para fechamento gracioso seguro.", false, false);
            }

            bool sent = proc.CloseMainWindow();
            return sent
                ? new GracefulCloseResult(true, $"Solicitação de fechamento gracioso enviada para '{expected.ProcessName}' (PID {expected.Pid}). Se houver dados não salvos, o próprio aplicativo solicitará confirmação.", false, false)
                : new GracefulCloseResult(false, "Não foi possível enviar fechamento gracioso à janela principal.", false, false);
        }
        catch (ArgumentException)
        {
            return new GracefulCloseResult(false, "Processo não está mais em execução.", false, false);
        }
        catch (Exception ex)
        {
            return new GracefulCloseResult(false, $"Falha controlada ao solicitar fechamento: {ex.Message}", false, false);
        }
    }
}
