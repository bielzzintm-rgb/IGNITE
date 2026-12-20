using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record SvcHostDiagnosticSnapshot(
    bool KeyPresent,
    long? ThresholdKb,
    string ThresholdValueKind,
    double PhysicalRamGb,
    long PhysicalRamKb,
    int LiveSvcHostCount,
    double TotalSvcHostWorkingSetMb,
    string ObservedModeLabel,
    string SimpleExplanation,
    string TechnicalDetails,
    bool WriteAllowedInProduction,
    DateTimeOffset CapturedUtc);

public sealed record HibernationDiagnosticSnapshot(
    bool IsHibernateEnabled,
    bool? FastStartupEnabled,
    int? HiberFileType,
    int? HiberFileSizePercent,
    long? HiberFileBytes,
    bool IsLaptopOrBatteryPresent,
    bool PowerCfgSupported,
    bool RestoreStateKnown,
    string PowerCfgStatesSummary,
    string SimpleStatusLabel,
    string ConsequencesWarning,
    string TechnicalDetails,
    DateTimeOffset CapturedUtc);

public sealed record HibernationMutationResult(
    bool Succeeded,
    ActionLifecycleState LifecycleState,
    string Summary,
    long? ReclaimedOrAllocatedBytes = null,
    string? SnapshotId = null);

/// <summary>
/// IGNITE 6.0 System Energy &amp; Service Host Diagnostics (docs/17_REGISTRO_ENERGIA_REFERENCIAS.md, AC235–AC238).
/// - SvcHostSplitThresholdInKB: strictly READ-ONLY diagnostic in production (no write method exposed!).
/// - Hibernation: read-only inspection via registry + powercfg /a + hiberfil.sys size; opt-in R2 disable/restore with CAS journal.
/// </summary>
public sealed class SystemEnergyAndHostService
{
    private const string HibernateScope = "system_hibernate_r2";

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    private readonly RecoveryJournalStore _journal;

    public SystemEnergyAndHostService(RecoveryJournalStore journal)
    {
        _journal = journal;
    }

    /// <summary>
    /// AC235–AC236: Strictly read-only SvcHostSplitThresholdInKB + live svchost process &amp; RAM diagnostic.
    /// </summary>
    public SvcHostDiagnosticSnapshot InspectSvcHostGrouping()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        ulong totalPhysBytes = GlobalMemoryStatusEx(ref mem) ? mem.ullTotalPhys : 0;
        long totalRamKb = (long)(totalPhysBytes / 1024UL);
        double totalRamGb = totalPhysBytes / (1024.0 * 1024.0 * 1024.0);

        bool keyPresent = false;
        long? thresholdKb = null;
        string kindLabel = "Ausente (Padrão do Windows)";

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var ctrl = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control", writable: false);
            if (ctrl is not null)
            {
                object? raw = ctrl.GetValue("SvcHostSplitThresholdInKB");
                if (raw is not null)
                {
                    keyPresent = true;
                    var rk = ctrl.GetValueKind("SvcHostSplitThresholdInKB");
                    kindLabel = rk.ToString();
                    if (rk == RegistryValueKind.DWord)
                        thresholdKb = unchecked((uint)(int)raw);
                    else if (rk == RegistryValueKind.QWord)
                        thresholdKb = (long)raw;
                }
            }
        }
        catch (Exception ex)
        {
            kindLabel = $"Indisponível ({ex.Message})";
        }

        int svcCount = 0;
        long wsBytes = 0;
        try
        {
            foreach (var p in Process.GetProcessesByName("svchost"))
            {
                try
                {
                    svcCount++;
                    wsBytes += p.WorkingSet64;
                }
                catch { /* protected process */ }
                finally { p.Dispose(); }
            }
        }
        catch { /* non-fatal */ }

        double wsMb = wsBytes / (1024.0 * 1024.0);
        string modeLabel;
        if (!keyPresent)
        {
            modeLabel = totalRamGb > 3.5
                ? "Padrão do Windows (serviços separados para maior segurança)"
                : "Padrão do Windows (agrupamento automático para pouca memória)";
        }
        else if (thresholdKb.HasValue && totalRamKb > 0 && thresholdKb.Value >= totalRamKb)
        {
            modeLabel = "Personalizado — serviços agrupados (limiar maior ou igual à RAM)";
        }
        else if (thresholdKb.HasValue)
        {
            modeLabel = "Personalizado — serviços separados (limiar abaixo da RAM física)";
        }
        else
        {
            modeLabel = "Desconhecido (tipo de valor não padrão)";
        }

        string simpleExplanation =
            "O Windows separa serviços em processos independentes para que uma falha em um deles não afete os demais. " +
            "Reduzir o número de processos alterando esse registro não garante ganho de FPS e pode reduzir proteção e estabilidade. " +
            "Por segurança, o IGNITE mantém este recurso exclusivamente como diagnóstico somente leitura.";

        string tech =
            $"HKLM\\SYSTEM\\CurrentControlSet\\Control\\SvcHostSplitThresholdInKB = " +
            $"{(thresholdKb.HasValue ? $"{thresholdKb.Value} KB (0x{thresholdKb.Value:X}, {kindLabel})" : kindLabel)} | " +
            $"RAM física: {totalRamGb:F1} GB ({totalRamKb:N0} KB) | " +
            $"Instâncias svchost ativas: {svcCount} ({wsMb:F0} MB Working Set agregado) | " +
            $"Escrita em produção: BLOQUEADA (AC236).";

        return new SvcHostDiagnosticSnapshot(
            keyPresent,
            thresholdKb,
            kindLabel,
            Math.Round(totalRamGb, 2),
            totalRamKb,
            svcCount,
            Math.Round(wsMb, 1),
            modeLabel,
            simpleExplanation,
            tech,
            WriteAllowedInProduction: Ignite60Contracts.IsSvcHostWriteAllowed(production: true),
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// AC237–AC238: Read-only hibernation inspection (registry state, hiberfil.sys observed size, powercfg /a, desktop vs laptop).
    /// </summary>
    public HibernationDiagnosticSnapshot InspectHibernation()
    {
        // P1-5 fix: fail-closed when power status cannot be read or BatteryFlag == 255 (Unknown)
        bool pwrKnown = GetSystemPowerStatus(out var pwr) && pwr.BatteryFlag != 255;
        bool isLaptop = !pwrKnown || (pwr.BatteryFlag & 128) == 0;

        bool enabled = false;
        bool regReadOk = false;
        int? hiberType = null;
        int? hiberPct = null;
        bool? fastStartup = null;

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var pwrKey = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power", writable: false);
            if (pwrKey is not null)
            {
                if (pwrKey.GetValue("HibernateEnabled") is int he) { enabled = he != 0; regReadOk = true; }
                else if (pwrKey.GetValue("HibernateEnabledDefault") is int hed) { enabled = hed != 0; regReadOk = true; }
                if (pwrKey.GetValue("HiberFileType") is int ht) hiberType = ht;
                if (pwrKey.GetValue("HiberFileSizePercent") is int hp) hiberPct = hp;
            }
            using var smPwr = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", writable: false);
            if (smPwr?.GetValue("HiberbootEnabled") is int hb)
            {
                fastStartup = hb != 0;
            }
        }
        catch { /* fail-closed below */ }

        long? hiberBytes = TryReadHiberFileSizeBytes();
        var (powerCfgOk, powerCfgSummary) = RunPowerCfgQueryAvailable();

        bool restoreKnown = regReadOk && powerCfgOk;
        string sizeText = hiberBytes.HasValue
            ? $"{hiberBytes.Value / (1024.0 * 1024.0 * 1024.0):F2} GB observados em hiberfil.sys"
            : (enabled ? "tamanho não legível sem acesso ao arquivo de sistema" : "0 GB (arquivo inativo)");

        string simpleStatus = enabled
            ? $"Hibernação ativada ({sizeText})"
            : "Hibernação desativada (espaço já liberado)";

        string warning = isLaptop
            ? "Atenção (notebook/bateria detectado): desativar a hibernação remove a proteção contra perda de dados quando a bateria acaba, desativa a Inicialização Rápida e a Suspensão Híbrida. Esta opção libera espaço em disco — NÃO é otimização de FPS."
            : "Desativar a hibernação pode liberar espaço em disco, mas desativa a Hibernação, a Inicialização Rápida e a proteção da Suspensão Híbrida em quedas de energia. Esta opção NÃO é otimização de FPS.";

        string tech =
            $"HibernateEnabled={enabled} | HiberFileType={hiberType?.ToString() ?? "Padrão"} | " +
            $"HiberFileSizePercent={hiberPct?.ToString() ?? "Padrão"} | FastStartup={fastStartup?.ToString() ?? "N/D"} | " +
            $"Laptop/Bateria={isLaptop} | RestoreKnown={restoreKnown} | powercfg /a: {powerCfgSummary}";

        return new HibernationDiagnosticSnapshot(
            enabled,
            fastStartup,
            hiberType,
            hiberPct,
            hiberBytes,
            isLaptop,
            powerCfgOk,
            restoreKnown,
            powerCfgSummary,
            simpleStatus,
            warning,
            tech,
            DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Runs fixed System32\powercfg.exe /hibernate off or /hibernate on with strict journal snapshot,
    /// exit-code verification AND independent post-readback (AC238). Must be invoked from elevated AdminBroker.
    /// </summary>
    public HibernationMutationResult SetHibernationElevated(bool enable, bool explicitR2Consent, bool noGameOrLiveActive, bool homologatedOverride = false)
    {
        if (!explicitR2Consent)
            return new(false, ActionLifecycleState.AwaitingConfirmation, "Confirmação explícita de mudança importante obrigatória.");
        if (!noGameOrLiveActive)
            return new(false, ActionLifecycleState.Blocked, "Operação bloqueada enquanto um jogo ou transmissão está ativo.");

        var before = InspectHibernation();
        bool allowed = Ignite60Contracts.EvaluateHibernateGate(
            supported: before.PowerCfgSupported,
            restoreKnown: before.RestoreStateKnown,
            consent: explicitR2Consent,
            policy: !before.IsLaptopOrBatteryPresent || enable, // Block disabling on battery/laptop by default; allow restoring ON
            homologated: homologatedOverride,
            automatic: false);

        if (!allowed)
        {
            string reason = before.IsLaptopOrBatteryPresent && !enable
                ? "Bloqueado em notebook/sistema com bateria para proteger contra perda de dados ao descarregar."
                : !before.RestoreStateKnown
                    ? "Bloqueado: não foi possível comprovar o estado anterior exato da hibernação para reversão segura."
                    : "Alteração de hibernação bloqueada até homologação específica neste equipamento (opção separada de armazenamento).";
            return new(false, ActionLifecycleState.Blocked, reason);
        }

        int? restoreType = before.HiberFileType;
        int? restoreSizePct = before.HiberFileSizePercent;
        if (enable)
        {
            // P1-5 fix: read saved HibernateScope snapshot on restore to enforce CAS and recover prior type/size!
            var saved = _journal.GetLatestSnapshotByScope(HibernateScope);
            if (saved is not null && saved.VerifyIntegrity() && !string.IsNullOrWhiteSpace(saved.PreviousValue))
            {
                string[] parts = saved.PreviousValue.Split('|');
                if (parts.Length >= 3)
                {
                    if (int.TryParse(parts[1], out int parsedType) && parsedType is 1 or 2) restoreType = parsedType;
                    if (int.TryParse(parts[2], out int parsedPct) && parsedPct is >= 40 and <= 100) restoreSizePct = parsedPct;
                }
            }
        }

        var corrId = Guid.NewGuid();
        string actionId = enable ? "system.hibernate.restore" : "system.hibernate.disable";
        string beforeState = $"{before.IsHibernateEnabled}|{before.HiberFileType?.ToString() ?? "default"}|{before.HiberFileSizePercent?.ToString() ?? "default"}|{before.FastStartupEnabled?.ToString() ?? "nd"}";
        string afterExpected = $"{enable}|{restoreType?.ToString() ?? "default"}|{restoreSizePct?.ToString() ?? "default"}|{before.FastStartupEnabled?.ToString() ?? "nd"}";

        var snap = RecoverySnapshot.Create(
            corrId,
            actionId,
            HibernateScope,
            userSid: null,
            providerVersion: "6.0.0",
            existedBefore: before.HiberFileBytes.HasValue,
            valueType: "HibernationState",
            previousValue: beforeState,
            appliedValue: afterExpected,
            rollbackKind: RollbackKind.CompareAndSwap);
        _journal.SaveSnapshot(snap);
        string snapId = snap.SnapshotId;

        var toggleRes = RunPowerCfgBounded(["/hibernate", enable ? "on" : "off"], 15_000);
        if (!toggleRes.Ok)
            return new(false, ActionLifecycleState.Failed, toggleRes.ErrorOrOutput, SnapshotId: snapId);

        // Restore custom hiberfile type & size if re-enabling and prior values were recorded
        if (enable && restoreType is 1 or 2)
        {
            var typeRes = RunPowerCfgBounded(["/h", "/type", restoreType == 1 ? "reduced" : "full"], 10_000);
            if (!typeRes.Ok)
                return new(false, ActionLifecycleState.Drifted, $"Hibernação reativada, mas falha ao restaurar tipo anterior: {typeRes.ErrorOrOutput}", SnapshotId: snapId);
        }
        if (enable && restoreSizePct is >= 40 and <= 100)
        {
            var pctRes = RunPowerCfgBounded(["/h", "/size", restoreSizePct.Value.ToString()], 10_000);
            if (!pctRes.Ok)
                return new(false, ActionLifecycleState.Drifted, $"Hibernação reativada, mas falha ao restaurar tamanho anterior: {pctRes.ErrorOrOutput}", SnapshotId: snapId);
        }

        // Independent readback verification
        var after = InspectHibernation();
        if (after.IsHibernateEnabled != enable)
        {
            return new(false, ActionLifecycleState.Drifted,
                "powercfg concluiu com código 0, mas a confirmação independente no Windows divergiu do estado esperado.",
                SnapshotId: snapId);
        }

        long? delta = before.HiberFileBytes.HasValue && after.HiberFileBytes.HasValue
            ? Math.Abs(before.HiberFileBytes.Value - after.HiberFileBytes.Value)
            : before.HiberFileBytes;

        return new(true, ActionLifecycleState.Persisted,
            enable
                ? $"Hibernação restaurada e confirmada no Windows ({after.SimpleStatusLabel})."
                : $"Hibernação desativada e confirmada no Windows ({after.SimpleStatusLabel}).",
            delta,
            snapId);
    }

    private static (bool Ok, string ErrorOrOutput) RunPowerCfgBounded(string[] args, int timeoutMs)
    {
        try
        {
            string powercfg = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
            if (!File.Exists(powercfg)) return (false, "System32\\powercfg.exe ausente.");

            var psi = new ProcessStartInfo(powercfg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc is null) return (false, "Não foi possível iniciar System32\\powercfg.exe.");

            // P1-5 fix: drain BOTH stdout and stderr concurrently with bounded wait + kill on timeout (zero deadlock or ExitCode crash!)
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(true); } catch { }
                return (false, $"Tempo esgotado ({timeoutMs}ms) ao executar powercfg.exe.");
            }

            Task.WaitAll([outTask, errTask], 2000);
            string stdout = outTask.IsCompletedSuccessfully ? outTask.Result : "";
            string stderr = errTask.IsCompletedSuccessfully ? errTask.Result : "";
            if (proc.ExitCode != 0)
                return (false, $"powercfg.exe retornou código {proc.ExitCode}: {(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim()}");

            return (true, stdout);
        }
        catch (Exception ex)
        {
            return (false, $"Erro ao executar powercfg.exe: {ex.Message}");
        }
    }

    private static long? TryReadHiberFileSizeBytes()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            string hiberPath = Path.Combine(sysRoot, "hiberfil.sys");
            var fi = new FileInfo(hiberPath);
            if (fi.Exists) return fi.Length;
        }
        catch { /* inaccessible without privilege or absent */ }
        return null;
    }

    private static (bool Ok, string Summary) RunPowerCfgQueryAvailable()
    {
        var res = RunPowerCfgBounded(["/a"], 8_000);
        if (!res.Ok) return (false, res.ErrorOrOutput);
        var lines = res.ErrorOrOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Take(6);
        return (true, string.Join(" | ", lines));
    }
}
