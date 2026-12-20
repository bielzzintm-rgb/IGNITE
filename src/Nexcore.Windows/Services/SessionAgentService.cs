using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record SessionStartupStatus(
    bool IsRegistered,
    string Scope,
    string RegistryPath,
    string? RegisteredCommand,
    string StatusSummary);

public sealed record ReapplyDecisionRecord(
    string ActionId,
    bool Allowed,
    bool Executed,
    ActionLifecycleState ResultState,
    string Detail);

/// <summary>
/// IGNITE 4.0 Session Background Agent &amp; Safe Reapply Controller (F23, docs/02_ARQUITETURA_BACKGROUND.md, AC77-AC80).
/// - Single-instance per SID/session mutex (never steals focus on --tray boot).
/// - Opt-in Windows logon startup via HKCU Run (clean readback + removal; zero hidden tasks).
/// - Strict SafeReapplyEngine gated by Ignite40Contracts.CanReapply (never reapplies tuning/drivers/R2/updates on boot).
/// - Anti-loop guard (max 1 reapply attempt per boot/resume cycle).
/// </summary>
public sealed class SessionAgentService : IDisposable
{
    public const string DefaultRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string StartupValueName = "IGNITE";

    private readonly BackgroundPolicyConfig _policy;
    private readonly RecoveryJournalStore _journal;
    private readonly PowerPlanService _powerPlans;
    private readonly HashSet<string> _attemptedThisCycle = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cycleLock = new();
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private bool _isPaused;
    private bool _disposed;

    public event EventHandler<bool>? PauseStateChanged;
    public event EventHandler? SystemResumed;

    public bool IsPaused => _isPaused;
    public bool IsSingleInstanceOwner => _ownsMutex;

    public SessionAgentService(
        RecoveryJournalStore journal,
        PowerPlanService powerPlans,
        BackgroundPolicyConfig? policy = null)
    {
        _journal = journal;
        _powerPlans = powerPlans;
        _policy = policy ?? BackgroundPolicyConfig.Default;
    }

    /// <summary>
    /// Invoked by the session Win32 WM_POWERBROADCAST listener when Windows resumes from sleep/hibernate.
    /// </summary>
    public void NotifySystemResumed()
    {
        ResetCycleGuard();
        SystemResumed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Acquires a per-user SID single-instance session mutex (AC77).
    /// </summary>
    public bool TryAcquireSingleInstance(string? customMutexSuffix = null)
    {
        if (_singleInstanceMutex is not null) return _ownsMutex;

        string sid = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        string sidHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..12];
        string name = string.IsNullOrWhiteSpace(customMutexSuffix)
            ? $@"Local\IGNITE_SessionAgent_{sidHash}"
            : $@"Local\IGNITE_SessionAgent_{sidHash}_{customMutexSuffix}";

        var m = new Mutex(initiallyOwned: true, name: name, createdNew: out bool createdNew);
        if (!createdNew)
        {
            // M-07 fix: do not leak Mutex handle when another instance already owns it
            m.Dispose();
            _ownsMutex = false;
            return false;
        }
        _singleInstanceMutex = m;
        _ownsMutex = true;
        return true;
    }

    public void SetPaused(bool paused)
    {
        if (_isPaused == paused) return;
        _isPaused = paused;
        PauseStateChanged?.Invoke(this, paused);
    }

    /// <summary>
    /// Reads live startup registration status from HKCU Run (supports isolated subKey override for safe testing).
    /// </summary>
    public SessionStartupStatus ReadStartupStatus(string? runSubKeyOverride = null)
    {
        string subKey = string.IsNullOrWhiteSpace(runSubKeyOverride) ? DefaultRunSubKey : runSubKeyOverride;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey, writable: false);
            string? val = key?.GetValue(StartupValueName)?.ToString();
            bool registered = !string.IsNullOrWhiteSpace(val);
            return new SessionStartupStatus(
                registered,
                "Usuário atual (HKCU\\Run)",
                $@"HKCU\{subKey}\{StartupValueName}",
                val,
                registered
                    ? "Ativo (inicia minimizado na bandeja ao fazer logon no Windows)."
                    : "Desativado (padrão opt-in preservado).");
        }
        catch (Exception ex)
        {
            return new SessionStartupStatus(false, "Usuário atual", $@"HKCU\{subKey}", null,
                $"Não foi possível consultar inicialização: {ex.Message}");
        }
    }

    /// <summary>
    /// Enables or disables opt-in IGNITE logon startup (--tray) with mandatory independent readback (AC78).
    /// </summary>
    public SessionStartupStatus SetStartupWithWindowsVerified(
        bool enable,
        string? executablePath = null,
        string? runSubKeyOverride = null)
    {
        string subKey = string.IsNullOrWhiteSpace(runSubKeyOverride) ? DefaultRunSubKey : runSubKeyOverride;
        string exe = executablePath ?? Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "IGNITE.exe");
        string desiredCommand = $"\"{exe}\" --tray";

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(subKey, writable: true);
            if (enable)
            {
                key.SetValue(StartupValueName, desiredCommand, RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(StartupValueName, throwOnMissingValue: false);
            }

            var readback = ReadStartupStatus(subKey);
            bool ok = enable
                ? readback.IsRegistered && string.Equals(readback.RegisteredCommand, desiredCommand, StringComparison.Ordinal)
                : !readback.IsRegistered;

            var corr = Guid.NewGuid();
            _journal.AppendJournal(
                corr,
                "background.startup.toggle",
                ok ? OperationState.Verified : OperationState.Failed,
                null,
                enable
                    ? (ok ? $"Inicialização com o Windows ativada e verificada ({desiredCommand})." : "Falha no readback ao ativar inicialização.")
                    : (ok ? "Inicialização com o Windows removida e ausência verificada." : "Falha no readback ao remover inicialização."));

            return readback with
            {
                StatusSummary = ok
                    ? (enable ? "Ativo e verificado via readback (inicia na bandeja)." : "Desativado e removido com verificação.")
                    : "Divergência no readback do Registro."
            };
        }
        catch (Exception ex)
        {
            return new SessionStartupStatus(false, "Usuário atual", $@"HKCU\{subKey}", null,
                $"Falha ao configurar inicialização: {ex.Message}");
        }
    }

    /// <summary>
    /// Safe opt-in logon/resume profile reapply strictly governed by Ignite40Contracts.CanReapply (AC79-AC80).
    /// NEVER runs automatically unless opt-in is enabled; NEVER touches tuning, drivers, uninstall, storage, or app updates.
    /// Anti-loop: each ledger entry is attempted at most once per logon/resume cycle.
    /// </summary>
    // M-07 + H-12 fix: fail-closed default (isHomologatedProfile=false), verify ledger integrity, thread-safe cycle guard, real CAS!
    public IReadOnlyList<ReapplyDecisionRecord> EvaluateAndReapplyOptInProfiles(
        bool reapplyOptInEnabled,
        bool hasConflictingOptimizers,
        bool isOnAcPower,
        bool isHomologatedProfile = false,
        bool dryRunOnly = false)
    {
        var results = new List<ReapplyDecisionRecord>();
        var integrity = _journal.CheckIntegrity();
        var entries = _journal.GetLedgerEntries(100)
            .Where(e => e.Durability == ActionDurability.ReappliedByAgent ||
                        e.LifecycleState is ActionLifecycleState.Persisted or ActionLifecycleState.Drifted)
            .ToList();

        foreach (var entry in entries)
        {
            if (!entry.VerifyIntegrity())
            {
                results.Add(new ReapplyDecisionRecord(entry.ActionId, false, false, ActionLifecycleState.Blocked,
                    "Linha do Action Ledger com integridade SHA-256 violada; reaplicação bloqueada."));
                continue;
            }

            bool added;
            lock (_cycleLock) { added = _attemptedThisCycle.Add(entry.LedgerKey); }
            if (!added)
            {
                results.Add(new ReapplyDecisionRecord(entry.ActionId, false, false, ActionLifecycleState.Blocked,
                    "Limite anti-loop atingido nesta sessão/ciclo."));
                continue;
            }

            // Detect current live state for Compare-and-Swap (fail-closed for actions without live CAS probe)
            bool casMatches = false;
            Guid? activeBeforeSwitch = null;
            if (entry.ActionId is "power.plan.switch" or "power.profile.maximum")
            {
                activeBeforeSwitch = _powerPlans.GetActivePlanGuid();
                bool alreadyActive = activeBeforeSwitch.HasValue &&
                    entry.AfterValue?.Contains(activeBeforeSwitch.Value.ToString("D"), StringComparison.OrdinalIgnoreCase) == true;
                if (alreadyActive)
                {
                    results.Add(new ReapplyDecisionRecord(entry.ActionId, true, false, ActionLifecycleState.Persisted,
                        "Perfil já ativo no Windows; nenhuma reescrita necessária."));
                    continue;
                }
                casMatches = activeBeforeSwitch.HasValue &&
                    (entry.BeforeValue?.Contains(activeBeforeSwitch.Value.ToString("D"), StringComparison.OrdinalIgnoreCase) == true);
            }

            var evidence = new ReapplyEvidence(
                OptIn: reapplyOptInEnabled,
                AcOrRuleOk: isOnAcPower || entry.ActionId == "gaming.rules.apply",
                NoConflict: !hasConflictingOptimizers,
                CasMatches: casMatches,
                JournalOk: integrity.IsHealthy,
                Homologated: isHomologatedProfile);

            bool allowed = Ignite40Contracts.CanReapply(entry.ActionId, _policy, evidence);
            if (!allowed)
            {
                string reason = _policy.NeverReapply.Contains(entry.ActionId)
                    ? "Bloqueado permanentemente por política never_reapply (hardware/drivers/R2/update)."
                    : !reapplyOptInEnabled ? "Reaplicação opt-in desativada nas configurações."
                    : !casMatches ? "Divergência externa detectada (Compare-and-Swap); reaplicação suspensa."
                    : "Pré-condição (CA, sem conflito, journal íntegro ou homologação) não atendida.";
                results.Add(new ReapplyDecisionRecord(entry.ActionId, false, false, ActionLifecycleState.Blocked, reason));
                continue;
            }

            if (dryRunOnly)
            {
                results.Add(new ReapplyDecisionRecord(entry.ActionId, true, false, ActionLifecycleState.Verified,
                    "Aprovado em todos os portões CanReapply (dry-run)."));
                continue;
            }

            if (entry.ActionId == "power.plan.switch" && Guid.TryParse(entry.TargetKey, out Guid targetPlan))
            {
                var outcome = _powerPlans.SwitchActivePlanVerified(targetPlan, activeBeforeSwitch, hasConflictingOptimizers);
                results.Add(new ReapplyDecisionRecord(entry.ActionId, true, outcome.Succeeded, outcome.State, outcome.Summary));
            }
            else
            {
                results.Add(new ReapplyDecisionRecord(entry.ActionId, true, false, ActionLifecycleState.Verified,
                    $"Ação '{entry.ActionId}' validada para reaplicação contextual na sessão."));
            }
        }

        return results;
    }

    public void ResetCycleGuard()
    {
        lock (_cycleLock) { _attemptedThisCycle.Clear(); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_singleInstanceMutex is not null)
        {
            try
            {
                if (_ownsMutex) _singleInstanceMutex.ReleaseMutex();
            }
            catch { /* ignore */ }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
    }
}
