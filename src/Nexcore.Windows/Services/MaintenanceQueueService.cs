using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record MaintenanceConflictSnapshot(
    bool HasAnyConflict,
    bool GameOrLiveActive,
    bool ServicingActive,
    bool PendingReboot,
    bool LowSystemDiskSpace,
    bool SevereInfectionActive,
    double SystemDriveFreeGb,
    IReadOnlyList<string> ActiveReasons,
    string Summary);

public sealed record HeavyLockAcquisitionResult(
    bool Acquired,
    MaintenanceJobRecord? Job,
    MaintenanceConflictSnapshot Conflicts,
    string ReasonCode,
    string Summary,
    IDisposable? LockLease);

/// <summary>
/// Machine-global heavy maintenance lock and SQLite-persisted job queue (F30; AC126, AC127, AC149).
/// C-02 &amp; M-03 hardened:
/// - Uses an exclusive OS lock file (FileStream FileShare.None + FileOptions.DeleteOnClose) instead of OS Mutex:
///   ZERO thread affinity across async/await ThreadPool continuations, automatic kernel release on process crash,
///   and NO split-brain Global\ -> Local\ fallback across elevation boundaries (fails closed as HEAVY_LOCK_BUSY).
/// - Never clobbers active cross-process jobs during ReconcileInterruptedJobs().
/// - Detects PendingFileRenameOperations and CBS\RebootInProgress alongside RebootPending/RebootRequired.
/// </summary>
public sealed class MaintenanceQueueService
{
    public const string DefaultLockFileName = "IGNITE_HeavyMaintenanceLock_v51.lock";
    private const double MinRecommendedFreeGb = 2.0;

    private static readonly HashSet<string> KnownGameOrLiveProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "obs64", "obs32", "streamlabs obs", "tiktok live studio", "xsplit.core",
        "valorant-win64-shipping", "cs2", "fortniteclient-win64-shipping", "r5apex",
        "league of legends", "dota2", "overwatch", "cod", "gta5", "eldenring"
    };

    private static readonly HashSet<string> ServicingProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "tiworker", "trustedinstaller", "dismhost", "dism"
    };

    private static readonly ConcurrentDictionary<string, byte> ActiveInProcessLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly RecoveryJournalStore _journal;
    private readonly string _lockFilePath;

    public MaintenanceQueueService(RecoveryJournalStore journal, string? customLockIdentifier = null)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        if (string.IsNullOrWhiteSpace(customLockIdentifier))
        {
            string lockDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "locks");
            Directory.CreateDirectory(lockDir);
            _lockFilePath = Path.Combine(lockDir, DefaultLockFileName);
        }
        else
        {
            // Sanitize custom identifier into isolated temp lock file for deterministic tests
            string safeName = string.Concat(customLockIdentifier.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
            string lockDir = Path.Combine(Path.GetTempPath(), "IGNITE_Locks");
            Directory.CreateDirectory(lockDir);
            _lockFilePath = Path.Combine(lockDir, safeName + ".lock");
        }
    }

    public string LockFilePath => _lockFilePath;

    /// <summary>
    /// Probes real machine state for conflicts that must block heavy scans, repairs, or servicing (AC126, AC127, AC149).
    /// </summary>
    public MaintenanceConflictSnapshot InspectConflicts(
        bool severeInfectionActive = false,
        bool? overrideGameOrLiveActive = null,
        bool? overrideServicingActive = null,
        bool? overridePendingReboot = null)
    {
        var reasons = new List<string>();

        bool gameOrLive = overrideGameOrLiveActive ?? DetectGameOrLiveProcess();
        if (gameOrLive) reasons.Add("Jogo ou transmissão (OBS/Live) ativa nesta sessão.");

        bool servicing = overrideServicingActive ?? DetectActiveServicingProcess();
        if (servicing) reasons.Add("Windows Servicing / TrustedInstaller / DISM já em execução.");

        bool pendingReboot = overridePendingReboot ?? DetectPendingRebootRegistry();
        if (pendingReboot) reasons.Add("Reinicialização pendente do Windows detectada (CBS / Windows Update / PendingFileRename).");

        double freeGb = GetSystemDriveFreeGb();
        bool lowSpace = freeGb < 0 || freeGb < MinRecommendedFreeGb; // M-03: fail closed if disk space cannot be read
        if (lowSpace)
        {
            reasons.Add(freeGb < 0
                ? "Não foi possível confirmar espaço livre no volume do sistema (fail-closed)."
                : $"Espaço livre insuficiente no volume do sistema ({freeGb:F2} GB < {MinRecommendedFreeGb:F0} GB).");
        }

        // Also derive severe infection from unmitigated Partial quarantine items in SQLite
        bool hasPartialVault = false;
        try
        {
            hasPartialVault = _journal.GetQuarantineRecords(50).Any(q => q.State == QuarantineTransactionState.Partial);
        }
        catch { /* non-fatal */ }

        bool effectiveSevere = severeInfectionActive || hasPartialVault;
        if (effectiveSevere) reasons.Add("Infecção ativa ou contenção incompleta sinalizada — reparo/tuning suspensos até triagem segura.");

        bool any = reasons.Count > 0;
        string summary = any
            ? $"Manutenção pesada bloqueada ({reasons.Count} conflito(s)): {string.Join(" ", reasons)}"
            : $"Sem conflitos ativos (disco do sistema: {freeGb:F1} GB livres). Fila exclusiva pronta.";

        return new MaintenanceConflictSnapshot(
            any, gameOrLive, servicing, pendingReboot, lowSpace, effectiveSevere, freeGb, reasons, summary);
    }

    /// <summary>
    /// Attempts to acquire the exclusive non-reentrant, cross-process heavy maintenance lock (C-02, AC126, AC149).
    /// Safe across async/await ThreadPool continuations; never falls back to a split-brain secondary lock.
    /// </summary>
    public HeavyLockAcquisitionResult TryAcquireHeavyJob(
        string jobKind,
        string actionId,
        string scope,
        bool manual,
        bool authorized,
        bool duringBoot = false,
        bool inOneClick = false,
        bool severeInfectionActive = false,
        bool allowDuringPendingReboot = false,
        bool? overrideGameOrLive = null,
        bool? overrideServicing = null,
        bool? overridePendingReboot = null)
    {
        var conflicts = InspectConflicts(
            severeInfectionActive,
            overrideGameOrLive,
            overrideServicing,
            allowDuringPendingReboot ? false : overridePendingReboot);

        bool gateAllowed = Ignite51Contracts.EvaluateHeavyMaintenanceGate(new HeavyMaintenanceGateInput(
            Manual: manual,
            Authorized: authorized,
            ConflictActive: conflicts.HasAnyConflict,
            DuringBoot: duringBoot,
            InOneClick: inOneClick,
            SevereInfectionActive: conflicts.SevereInfectionActive));

        if (!gateAllowed)
        {
            string reason = !manual ? "NOT_MANUAL"
                : !authorized ? "CONSENT_REQUIRED"
                : duringBoot ? "BLOCKED_DURING_BOOT"
                : inOneClick ? "BLOCKED_IN_ONE_CLICK"
                : conflicts.SevereInfectionActive ? "BLOCKED_SEVERE_INFECTION"
                : "CONFLICT_ACTIVE";

            return new HeavyLockAcquisitionResult(
                false, null, conflicts, reason,
                $"Operação pesada '{actionId}' bloqueada ({reason}): {conflicts.Summary}",
                null);
        }

        if (!ActiveInProcessLocks.TryAdd(_lockFilePath, 1))
        {
            return new HeavyLockAcquisitionResult(
                false, null, conflicts, "HEAVY_LOCK_BUSY",
                "Outra operação pesada de manutenção/segurança já está em andamento neste processo (fila exclusiva ativa).",
                null);
        }

        FileStream? lockStream = null;
        try
        {
            string? dir = Path.GetDirectoryName(_lockFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                if (ClamAvEngineService.HasReparsePointInChain(dir))
                {
                    throw new InvalidOperationException("Reparse point detectado no diretório de lock.");
                }
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(_lockFilePath) && (File.GetAttributes(_lockFilePath) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Reparse point detectado no arquivo de lock.");
            }

            // Exclusive OS file lock: zero thread affinity, kernel auto-releases on crash, no elevation split-brain
            lockStream = new FileStream(
                _lockFilePath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);

            ApplySafeLockFileAcl(_lockFilePath);

            var job = MaintenanceJobRecord.Create(
                jobKind, actionId, scope, MaintenanceJobState.Running,
                progressPercent: null,
                summary: $"Job iniciado na fila exclusiva de manutenção ({actionId}).");
            _journal.UpsertMaintenanceJob(job);

            return new HeavyLockAcquisitionResult(
                true, job, conflicts, "LOCK_ACQUIRED",
                $"Fila exclusiva adquirida ({job.JobId}).",
                new FileLockLease(_lockFilePath, lockStream));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ActiveInProcessLocks.TryRemove(_lockFilePath, out _);
            try { lockStream?.Dispose(); } catch { /* ignore */ }
            return new HeavyLockAcquisitionResult(
                false, null, conflicts, "HEAVY_LOCK_BUSY",
                "Outra operação pesada de manutenção/segurança já detém a fila exclusiva nesta máquina.",
                null);
        }
        catch (Exception ex)
        {
            ActiveInProcessLocks.TryRemove(_lockFilePath, out _);
            try { lockStream?.Dispose(); } catch { /* ignore */ }
            return new HeavyLockAcquisitionResult(
                false, null, conflicts, "LOCK_ERROR",
                $"Falha ao adquirir lock global de manutenção: {ex.Message}",
                null);
        }
    }

    public MaintenanceJobRecord CompleteJob(
        MaintenanceJobRecord job,
        MaintenanceJobState finalState,
        string summary,
        int? progressPercent = null)
    {
        ArgumentNullException.ThrowIfNull(job);
        var updated = MaintenanceJobRecord.Create(
            job.JobKind, job.ActionId, job.Scope, finalState, progressPercent, summary,
            existingJobId: job.JobId, startedUtc: job.StartedUtc, updatedUtc: DateTimeOffset.UtcNow);
        _journal.UpsertMaintenanceJob(updated);
        return updated;
    }

    public IReadOnlyList<MaintenanceJobRecord> GetRecentJobs(int limit = 50) =>
        _journal.GetMaintenanceJobs(limit);

    /// <summary>
    /// Reconciles interrupted jobs ONLY when no live process currently holds the global heavy lock (M-03, AC127).
    /// </summary>
    public IReadOnlyList<MaintenanceJobRecord> ReconcileInterruptedJobs()
    {
        if (IsHeavyLockCurrentlyHeld())
        {
            return Array.Empty<MaintenanceJobRecord>();
        }

        var interrupted = _journal.GetInterruptedMaintenanceJobs();
        var reconciled = new List<MaintenanceJobRecord>();
        foreach (var job in interrupted)
        {
            var updated = MaintenanceJobRecord.Create(
                job.JobKind, job.ActionId, job.Scope,
                MaintenanceJobState.Interrupted,
                job.ProgressPercent,
                $"Interrompido por encerramento/reinicialização anterior (estado anterior: {job.State}). Revalide antes de prosseguir.",
                existingJobId: job.JobId,
                startedUtc: job.StartedUtc,
                updatedUtc: DateTimeOffset.UtcNow);
            _journal.UpsertMaintenanceJob(updated);
            reconciled.Add(updated);
        }
        return reconciled;
    }

    public bool IsHeavyLockCurrentlyHeld()
    {
        if (ActiveInProcessLocks.ContainsKey(_lockFilePath)) return true;
        if (!File.Exists(_lockFilePath)) return false;
        try
        {
            using var probe = new FileStream(_lockFilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool DetectPendingRebootRegistry()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using (var cbs = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            {
                if (cbs is not null) return true;
            }
            using (var cbsProg = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootInProgress"))
            {
                if (cbsProg is not null) return true;
            }
            using (var wu = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            {
                if (wu is not null) return true;
            }
            using (var sm = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
            {
                if (sm?.GetValue("PendingFileRenameOperations") is string[] ops && ops.Any(s => !string.IsNullOrWhiteSpace(s)))
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool DetectGameOrLiveProcess()
    {
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (KnownGameOrLiveProcesses.Contains(p.ProcessName)) return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool DetectActiveServicingProcess()
    {
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                using (p)
                {
                    if (ServicingProcessNames.Contains(p.ProcessName)) return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static double GetSystemDriveFreeGb()
    {
        try
        {
            string? root = Path.GetPathRoot(Environment.SystemDirectory);
            if (string.IsNullOrEmpty(root)) return -1;
            var di = new DriveInfo(root);
            return di.IsReady ? di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0) : -1;
        }
        catch
        {
            return -1;
        }
    }

    private static void ApplySafeLockFileAcl(string path)
    {
        try
        {
            var fi = new FileInfo(path);
            var sec = new FileSecurity();
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var userSid = WindowsIdentity.GetCurrent().User;
            if (userSid is not null)
            {
                sec.AddAccessRule(new FileSystemAccessRule(userSid, FileSystemRights.FullControl, AccessControlType.Allow));
            }
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, AccessControlType.Allow));
            fi.SetAccessControl(sec);
        }
        catch
        {
            // Non-NTFS or restricted sandbox: exclusive FileShare.None still holds.
        }
    }

    private sealed class FileLockLease(string key, FileStream stream) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { stream.Dispose(); } catch { /* ignore */ }
            ActiveInProcessLocks.TryRemove(key, out _);
        }
    }
}
