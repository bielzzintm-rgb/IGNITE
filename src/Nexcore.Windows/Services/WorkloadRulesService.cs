using System.Diagnostics;
using System.Runtime.InteropServices;
using Nexcore.Core.Contracts;
using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public enum WorkloadRuleActionKind
{
    PriorityAboveNormal,   // Target game only (NEVER High / Realtime)
    PriorityBelowNormal,   // Non-essential secondary background app
    EcoQoSEnable,          // Windows ProcessPowerThrottling EcoQoS for background app
    CpuSetAssign           // Opt-in SetProcessDefaultCpuSets
}

public sealed record WorkloadAppliedRuleRecord(
    int Pid,
    DateTime StartTimeUtc,
    string ProcessName,
    WorkloadRuleActionKind RuleKind,
    ProcessPriorityClass OriginalPriority,
    DateTimeOffset AppliedUtc);

public sealed record WorkloadRuleOutcome(
    bool Succeeded,
    bool VerifiedByReadback,
    ActionLifecycleState State,
    int Pid,
    string ProcessName,
    string? BeforeValue,
    string? AfterValue,
    string Summary);

/// <summary>
/// Real Win32 Workload Balance 2.0 rules engine (F24 / gaming.rules.apply, AC87).
/// Enforces strict IGNITE 4.0 guardrails:
/// - ONLY AboveNormal / BelowNormal priority (NEVER High / Realtime).
/// - EcoQoS via official SetProcessInformation(ProcessPowerThrottling).
/// - CPU Sets via official SetProcessDefaultCpuSets.
/// - Revalidates PID + StartTimeUtc before apply and before Compare-and-Swap rollback.
/// - NEVER touches protected processes, anti-cheat, Session 0, Windows audio, or live capture/encoder processes.
/// </summary>
public sealed class WorkloadRulesService
{
    private const uint PROCESS_SET_INFORMATION = 0x0200;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int ProcessPowerThrottlingInfoClass = 4;
    private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
    private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;

    private static readonly HashSet<string> LiveEncoderAndAudioProtected = new(StringComparer.OrdinalIgnoreCase)
    {
        "obs64", "obs32", "obs-ffmpeg-mux", "tiktok live studio", "audiodg", "voicemeeter",
        "voicemeeterpro", "voicemeeter8", "streamlabs obs", "nvcontainer", "amddvr", "radeonsoftware"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        nint hProcess,
        int processInformationClass,
        ref PROCESS_POWER_THROTTLING_STATE processInformation,
        int processInformationSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDefaultCpuSets(
        nint hProcess,
        uint[]? cpuSetIds,
        uint cpuSetIdCount);

    private readonly object _sync = new();
    // M-07 fix: key by (Pid, RuleKind) so applying EcoQoS + PriorityBelowNormal never loses track of either rule
    private readonly Dictionary<(int Pid, WorkloadRuleActionKind Kind), WorkloadAppliedRuleRecord> _activeRules = [];

    public IReadOnlyList<WorkloadAppliedRuleRecord> GetActiveRules()
    {
        lock (_sync)
        {
            return _activeRules.Values.ToList();
        }
    }

    public static bool IsForbiddenWorkloadTarget(string processName, int sessionId, bool isLiveEncoderProtected = true)
    {
        if (sessionId == 0) return true;
        if (SafetyPolicy.IsProtectedProcess(processName)) return true;
        if (isLiveEncoderProtected && LiveEncoderAndAudioProtected.Contains(processName)) return true;
        return false;
    }

    /// <summary>
    /// Applies a single opt-in reversible workload rule to a validated PID + StartTimeUtc target
    /// and verifies the change via independent readback.
    /// </summary>
    public WorkloadRuleOutcome ApplyRuleVerified(
        int pid,
        DateTime expectedStartTimeUtc,
        WorkloadRuleActionKind ruleKind,
        uint[]? cpuSetIds = null,
        bool hasConflictingOptimizers = false)
    {
        if (hasConflictingOptimizers)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Blocked, pid, "N/D", null, null,
                "Conflito detectado com otimizador externo; regras de workload suspensas.");
        }

        if (pid <= 4 || pid == Environment.ProcessId)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Blocked, pid, "System/Self", null, null,
                "PID de sistema ou do próprio IGNITE bloqueado.");
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            string name = proc.ProcessName;
            int sessionId = proc.SessionId;
            DateTime actualStartUtc = proc.StartTime.ToUniversalTime();

            if (Math.Abs((actualStartUtc - expectedStartTimeUtc).TotalSeconds) > 2.0)
            {
                return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Drifted, pid, name, null, null,
                    "Identidade PID+StartTimeUtc divergiu (possível reutilização de PID); operação cancelada.");
            }

            // M-07 fix: protect live capture/encoder & audio processes across ALL rule kinds (never alter OBS/TikTok/audiodg)
            if (IsForbiddenWorkloadTarget(name, sessionId, isLiveEncoderProtected: true))
            {
                return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Blocked, pid, name, null, null,
                    $"Processo '{name}' (Session {sessionId}) é protegido (sistema/anti-cheat/áudio/encoder).");
            }

            ProcessPriorityClass beforePriority = proc.PriorityClass;

            switch (ruleKind)
            {
                case WorkloadRuleActionKind.PriorityAboveNormal:
                case WorkloadRuleActionKind.PriorityBelowNormal:
                {
                    var targetClass = ruleKind == WorkloadRuleActionKind.PriorityAboveNormal
                        ? ProcessPriorityClass.AboveNormal
                        : ProcessPriorityClass.BelowNormal;

                    proc.PriorityClass = targetClass;
                    proc.Refresh();
                    var readback = proc.PriorityClass;
                    bool verified = readback == targetClass;

                    if (verified)
                    {
                        lock (_sync)
                        {
                            _activeRules.TryAdd((pid, ruleKind), new WorkloadAppliedRuleRecord(
                                pid, actualStartUtc, name, ruleKind, beforePriority, DateTimeOffset.UtcNow));
                        }
                    }

                    return new WorkloadRuleOutcome(
                        verified, verified,
                        verified ? ActionLifecycleState.Verified : ActionLifecycleState.Failed,
                        pid, name,
                        $"Priority={beforePriority}",
                        $"Priority={readback}",
                        verified
                            ? $"Prioridade de '{name}' (PID {pid}) ajustada de {beforePriority} para {readback} e verificada."
                            : $"Readback de prioridade retornou {readback} (esperado {targetClass}).");
                }

                case WorkloadRuleActionKind.EcoQoSEnable:
                {
                    nint hProc = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (hProc == nint.Zero)
                    {
                        return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, name, null, null,
                            $"OpenProcess negado para EcoQoS em '{name}' (Win32={Marshal.GetLastWin32Error()}).");
                    }
                    try
                    {
                        var state = new PROCESS_POWER_THROTTLING_STATE
                        {
                            Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                            ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                            StateMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED
                        };
                        bool ok = SetProcessInformation(hProc, ProcessPowerThrottlingInfoClass, ref state, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
                        if (!ok)
                        {
                            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, name, "EcoQoS=Off", null,
                                $"SetProcessInformation(EcoQoS) falhou (Win32={Marshal.GetLastWin32Error()}).");
                        }

                        lock (_sync)
                        {
                            _activeRules.TryAdd((pid, ruleKind), new WorkloadAppliedRuleRecord(
                                pid, actualStartUtc, name, ruleKind, beforePriority, DateTimeOffset.UtcNow));
                        }

                        // H-13 fix: Win32 SetProcessInformation(EcoQoS) does not expose readback; report VerifiedByReadback=false honestly!
                        return new WorkloadRuleOutcome(true, false, ActionLifecycleState.Verified, pid, name,
                            "EcoQoS=Off", "EcoQoS=On",
                            $"EcoQoS (ProcessPowerThrottling) aplicado em '{name}' (PID {pid}; sem API Win32 de readback independente).");
                    }
                    finally
                    {
                        CloseHandle(hProc);
                    }
                }

                case WorkloadRuleActionKind.CpuSetAssign:
                {
                    if (cpuSetIds is null || cpuSetIds.Length == 0)
                    {
                        return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Blocked, pid, name, null, null,
                            "Lista de CPU Set IDs vazia.");
                    }

                    nint hProc = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (hProc == nint.Zero)
                    {
                        return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, name, null, null,
                            $"OpenProcess negado para CPU Sets em '{name}'.");
                    }
                    try
                    {
                        bool ok = SetProcessDefaultCpuSets(hProc, cpuSetIds, (uint)cpuSetIds.Length);
                        if (!ok)
                        {
                            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, name, "CpuSets=Default", null,
                                $"SetProcessDefaultCpuSets falhou (Win32={Marshal.GetLastWin32Error()}).");
                        }

                        lock (_sync)
                        {
                            _activeRules.TryAdd((pid, ruleKind), new WorkloadAppliedRuleRecord(
                                pid, actualStartUtc, name, ruleKind, beforePriority, DateTimeOffset.UtcNow));
                        }

                        return new WorkloadRuleOutcome(true, false, ActionLifecycleState.Verified, pid, name,
                            "CpuSets=Default", $"CpuSets=[{string.Join(",", cpuSetIds)}]",
                            $"CPU Sets aplicados em '{name}' (PID {pid}).");
                    }
                    finally
                    {
                        CloseHandle(hProc);
                    }
                }

                default:
                    return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Blocked, pid, name, null, null,
                        "Tipo de regra de workload não suportado.");
            }
        }
        catch (ArgumentException)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Unavailable, pid, "Exited", null, null,
                $"Processo PID {pid} já encerrado.");
        }
        catch (Exception ex)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, "N/D", null, null,
                $"Erro ao aplicar regra de workload: {ex.Message}");
        }
    }

    /// <summary>
    /// Restores a previously applied workload rule using strict PID + StartTimeUtc + Compare-and-Swap guard.
    /// </summary>
    public WorkloadRuleOutcome RestoreRuleCompareAndSwap(int pid)
    {
        List<WorkloadAppliedRuleRecord> records;
        lock (_sync)
        {
            records = _activeRules.Values.Where(r => r.Pid == pid).ToList();
        }

        if (records.Count == 0)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Unavailable, pid, "N/D", null, null,
                "Nenhuma regra ativa registrada para este PID.");
        }

        WorkloadRuleOutcome? lastOutcome = null;
        foreach (var record in records)
        {
            lastOutcome = RestoreSingleRecordCompareAndSwap(record);
        }
        return lastOutcome!;
    }

    private WorkloadRuleOutcome RestoreSingleRecordCompareAndSwap(WorkloadAppliedRuleRecord record)
    {
        int pid = record.Pid;
        var key = (pid, record.RuleKind);

        try
        {
            using var proc = Process.GetProcessById(pid);
            DateTime actualStartUtc = proc.StartTime.ToUniversalTime();
            if (Math.Abs((actualStartUtc - record.StartTimeUtc).TotalSeconds) > 2.0)
            {
                lock (_sync) { _activeRules.Remove(key); }
                return new WorkloadRuleOutcome(true, true, ActionLifecycleState.RolledBack, pid, record.ProcessName,
                    null, "ProcessReplaced", "Processo original já encerrou (PID reutilizado); registro limpo sem tocar no novo processo.");
            }

            if (record.RuleKind is WorkloadRuleActionKind.PriorityAboveNormal or WorkloadRuleActionKind.PriorityBelowNormal)
            {
                var expectedApplied = record.RuleKind == WorkloadRuleActionKind.PriorityAboveNormal
                    ? ProcessPriorityClass.AboveNormal
                    : ProcessPriorityClass.BelowNormal;

                var current = proc.PriorityClass;
                if (current != expectedApplied)
                {
                    lock (_sync) { _activeRules.Remove(key); }
                    return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Drifted, pid, record.ProcessName,
                        $"Priority={current}", $"Priority={record.OriginalPriority}",
                        $"Drift detectado: prioridade atual ({current}) difere da aplicada ({expectedApplied}); rollback não sobrescreveu ajuste externo.");
                }

                proc.PriorityClass = record.OriginalPriority;
                proc.Refresh();
                bool verified = proc.PriorityClass == record.OriginalPriority;
                if (verified)
                {
                    lock (_sync) { _activeRules.Remove(key); }
                }

                return new WorkloadRuleOutcome(
                    verified, verified,
                    verified ? ActionLifecycleState.RolledBack : ActionLifecycleState.Failed,
                    pid, record.ProcessName,
                    $"Priority={expectedApplied}", $"Priority={proc.PriorityClass}",
                    verified
                        ? $"Prioridade original ({record.OriginalPriority}) restaurada em '{record.ProcessName}'."
                        : "Falha ao confirmar restauração da prioridade.");
            }

            // H-13 fix: fail closed when OpenProcess or Win32 restore fails; never falsely report RolledBack!
            nint hProc = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == nint.Zero)
            {
                return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, record.ProcessName,
                    record.RuleKind.ToString(), null,
                    $"OpenProcess falhou ao restaurar {record.RuleKind} (Win32={Marshal.GetLastWin32Error()}).");
            }

            bool restoredOk;
            try
            {
                if (record.RuleKind == WorkloadRuleActionKind.EcoQoSEnable)
                {
                    var off = new PROCESS_POWER_THROTTLING_STATE
                    {
                        Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                        ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED,
                        StateMask = 0
                    };
                    restoredOk = SetProcessInformation(hProc, ProcessPowerThrottlingInfoClass, ref off, Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
                }
                else
                {
                    restoredOk = SetProcessDefaultCpuSets(hProc, null, 0);
                }
            }
            finally
            {
                CloseHandle(hProc);
            }

            if (!restoredOk)
            {
                return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, record.ProcessName,
                    record.RuleKind.ToString(), null,
                    $"Win32 falhou ao reverter {record.RuleKind} (Win32={Marshal.GetLastWin32Error()}).");
            }

            lock (_sync) { _activeRules.Remove(key); }
            return new WorkloadRuleOutcome(true, false, ActionLifecycleState.RolledBack, pid, record.ProcessName,
                record.RuleKind.ToString(), "DefaultRestored",
                $"Regra {record.RuleKind} revertida para o padrão em '{record.ProcessName}'.");
        }
        catch (ArgumentException)
        {
            lock (_sync) { _activeRules.Remove(key); }
            return new WorkloadRuleOutcome(true, true, ActionLifecycleState.RolledBack, pid, record.ProcessName,
                null, "ProcessExited", "Processo já encerrado; regra removida.");
        }
        catch (InvalidOperationException)
        {
            lock (_sync) { _activeRules.Remove(key); }
            return new WorkloadRuleOutcome(true, true, ActionLifecycleState.RolledBack, pid, record.ProcessName,
                null, "ProcessExited", "Processo encerrou durante a restauração; registro limpo.");
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return new WorkloadRuleOutcome(false, false, ActionLifecycleState.Failed, pid, record.ProcessName,
                record.RuleKind.ToString(), null,
                $"Erro Win32 ao restaurar regra em '{record.ProcessName}': {ex.Message}");
        }
    }

    public IReadOnlyList<WorkloadRuleOutcome> RestoreAllRules()
    {
        int[] pids;
        lock (_sync)
        {
            pids = _activeRules.Keys.Select(k => k.Pid).Distinct().ToArray();
        }
        return pids.Select(RestoreRuleCompareAndSwap).ToList();
    }
}
