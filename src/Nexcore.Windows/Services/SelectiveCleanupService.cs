using System.Diagnostics;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record SelectiveCleanupPreviewReport(
    DateTimeOffset ScannedUtc,
    TempScanSummary TempSummary,
    IReadOnlyList<string> ProtectedExclusionsSummary,
    string ComponentStoreStatus,
    string Summary);

public sealed record ComponentStoreOperationReport(
    string ActionId,
    MaintenanceJobState State,
    int ExitCode,
    bool CleanupRecommended,
    string ReclaimableSummary,
    string Summary);

/// <summary>
/// Selective cleanup &amp; Component Store service for Saúde do PC (F29; AC124, AC125).
/// Directly REUSES StorageCleanupService (F11) without duplicating temp scanning/deletion logic!
/// HARDENED (M-01, M-03):
/// - Canonicalizes candidate paths via Path.GetFullPath (fail closed on error) before marker matching.
/// - Protects Downloads, Documents/Documentos, Desktop/Área de Trabalho, Pictures/Imagens, Videos/Vídeos,
///   OneDrive, browser profiles/cookies (Chrome/Edge/Firefox/Brave), game saves (Saved Games/My Games/Steam),
///   IGNITE/NEXCORE recovery &amp; quarantine dirs, pagefile.sys/hiberfil.sys, Windows.old, DriverStore, WinSxS,
///   Windows Event Logs, and Windows Defender.
/// - Maps DISM TimedOut -> Inconclusive and ExitCode 3010 -> AwaitingReboot; completes SQLite job on all exit paths.
/// </summary>
public sealed class SelectiveCleanupService
{
    private static readonly string[] ProtectedSegmentMarkers =
    [
        @"\downloads\", @"\documents\", @"\documentos\", @"\desktop\", @"\área de trabalho\",
        @"\pictures\", @"\imagens\", @"\videos\", @"\vídeos\",
        @"\onedrive", @"\saved games\", @"\my games\", @"\steam\userdata\",
        @"\google\chrome\user data\", @"\microsoft\edge\user data\",
        @"\mozilla\firefox\profiles\", @"\bravesoftware\",
        @"\windows.old\", @"\driverstore\", @"\winsxs\",
        @"\windows defender\", @"\ignite\quarantine\", @"\ignite\recovery\", @"\nexcore\recovery\",
        @"\system32\winevt\logs\"
    ];

    private static readonly HashSet<string> ProtectedSystemFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "ntuser.dat"
    };

    private readonly StorageCleanupService _baseCleanup;
    private readonly MaintenanceQueueService _queue;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>> _runner;

    public SelectiveCleanupService(
        StorageCleanupService baseCleanup,
        MaintenanceQueueService queue,
        Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>>? runner = null)
    {
        _baseCleanup = baseCleanup ?? throw new ArgumentNullException(nameof(baseCleanup));
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _runner = runner ?? RunDismComponentProcessAsync;
    }

    public static bool IsProtectedPersonalOrSecurityPath(string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath)) return true;

        string full;
        try
        {
            full = Path.GetFullPath(candidatePath.Trim());
        }
        catch
        {
            return true; // M-01: fail closed on invalid path
        }

        string fileName = Path.GetFileName(full);
        if (ProtectedSystemFileNames.Contains(fileName)) return true;

        string padded = full.EndsWith('\\') ? full : full + "\\";
        foreach (string marker in ProtectedSegmentMarkers)
        {
            if (padded.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public SelectiveCleanupPreviewReport PreviewSelectiveCleanup(IReadOnlyCollection<string>? customRoots = null)
    {
        var raw = _baseCleanup.ScanEligibleTempFiles(customRoots);
        var safeItems = raw.Items
            .Where(i => !IsProtectedPersonalOrSecurityPath(i.FullPath))
            .ToList();

        long eligibleBytes = safeItems.Where(i => i.IsEligible).Sum(i => i.SizeBytes);
        int eligibleCount = safeItems.Count(i => i.IsEligible);

        var safeSummary = new TempScanSummary(
            safeItems, eligibleBytes, eligibleCount,
            raw.SkippedReparseCount, raw.SkippedInUseCount, raw.ScannedUtc);

        IReadOnlyList<string> exclusions =
        [
            "Downloads, Documentos, Área de Trabalho, Imagens, Vídeos e nuvem (OneDrive): PROTEGIDOS",
            "Saves de jogos (Saved Games/My Games/Steam) e perfis/cookies/senhas de navegadores: PROTEGIDOS",
            "Logs do Windows, Windows Defender, DriverStore, WinSxS manual, Recovery e Cofre IGNITE: PROTEGIDOS"
        ];

        double mb = eligibleBytes / (1024.0 * 1024.0);
        string summary = $"Prévia reutilizando motor F11: {eligibleCount} arquivo(s) temporário(s) elegível(is) (~{mb:F2} MB estimados). Nenhum item foi removido.";

        return new SelectiveCleanupPreviewReport(
            DateTimeOffset.UtcNow, safeSummary, exclusions,
            "DISM Component Store: consulta sob demanda (nunca usa /ResetBase).", summary);
    }

    public SafeDeleteOutcome ExecuteConfirmedTempCleanup(
        IReadOnlyList<TempCleanupCandidate> confirmedItems,
        IReadOnlyCollection<string> allowedRoots,
        bool explicitR2Consent)
    {
        if (!explicitR2Consent)
        {
            return new SafeDeleteOutcome(0, 0, confirmedItems.Count, ["Limpeza R2 bloqueada: confirmação explícita obrigatória."]);
        }

        var filtered = confirmedItems
            .Where(i => i.IsEligible && !IsProtectedPersonalOrSecurityPath(i.FullPath))
            .ToList();

        return _baseCleanup.DeleteConfirmedFiles(filtered, allowedRoots);
    }

    public static ProcessStartInfo BuildComponentStoreCommand(bool cleanup)
    {
        string dism = Path.Combine(Environment.SystemDirectory, "dism.exe");
        var args = cleanup
            ? new[] { "/Online", "/Cleanup-Image", "/StartComponentCleanup" }
            : new[] { "/Online", "/Cleanup-Image", "/AnalyzeComponentStore" };

        if (Ignite51Contracts.ContainsForbiddenDismCleanupFlag(args))
        {
            throw new InvalidOperationException("Forbidden DISM Component Store flag detected (/ResetBase is strictly prohibited).");
        }

        var psi = new ProcessStartInfo(dism)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    public async Task<ComponentStoreOperationReport> AnalyzeComponentStoreAsync(bool authorized, CancellationToken ct = default)
    {
        var lockAttempt = _queue.TryAcquireHeavyJob(
            "ComponentStoreAnalyze", "storage.component.analyze", "WinSxS Component Store",
            manual: true, authorized: authorized);

        if (!lockAttempt.Acquired || lockAttempt.Job is null || lockAttempt.LockLease is null)
        {
            return new ComponentStoreOperationReport(
                "storage.component.analyze", MaintenanceJobState.Blocked, -1, false, "N/D", lockAttempt.Summary);
        }

        using (lockAttempt.LockLease)
        {
            try
            {
                var psi = BuildComponentStoreCommand(cleanup: false);
                var proc = await _runner(psi, TimeSpan.FromMinutes(10), ct);
                string text = (proc.StdOut ?? string.Empty) + "\n" + (proc.StdErr ?? string.Empty);

                bool recommended = text.Contains("Component Store Cleanup Recommended : Yes", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("Limpeza do Repositório de Componentes Recomendada : Sim", StringComparison.OrdinalIgnoreCase);

                var state = proc.TimedOut
                    ? MaintenanceJobState.Inconclusive
                    : proc.ExitCode == 0
                        ? MaintenanceJobState.CompletedVerified
                        : proc.ExitCode == 3010
                            ? MaintenanceJobState.AwaitingReboot
                            : proc.ExitCode == 740
                                ? MaintenanceJobState.Blocked
                                : MaintenanceJobState.Failed;

                string reclaimable = recommended ? "Limpeza recomendada pelo DISM (sem /ResetBase)" : "Não recomendada / N/D";
                string summary = state == MaintenanceJobState.CompletedVerified
                    ? $"Análise DISM concluída (código 0). {reclaimable}."
                    : $"DISM AnalyzeComponentStore retornou estado {state} (código {proc.ExitCode}).";

                _queue.CompleteJob(lockAttempt.Job, state, summary, state == MaintenanceJobState.CompletedVerified ? 100 : null);
                return new ComponentStoreOperationReport("storage.component.analyze", state, proc.ExitCode, recommended, reclaimable, summary);
            }
            catch (Exception ex)
            {
                _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Failed, $"Exceção em AnalyzeComponentStore: {ex.Message}");
                throw;
            }
        }
    }

    public async Task<ComponentStoreOperationReport> RunComponentStoreCleanupAsync(bool explicitR2Consent, CancellationToken ct = default)
    {
        var lockAttempt = _queue.TryAcquireHeavyJob(
            "ComponentStoreCleanup", "storage.component.cleanup", "WinSxS Component Store (sem /ResetBase)",
            manual: true, authorized: explicitR2Consent);

        if (!lockAttempt.Acquired || lockAttempt.Job is null || lockAttempt.LockLease is null)
        {
            return new ComponentStoreOperationReport(
                "storage.component.cleanup", MaintenanceJobState.Blocked, -1, false, "N/D", lockAttempt.Summary);
        }

        using (lockAttempt.LockLease)
        {
            try
            {
                var psi = BuildComponentStoreCommand(cleanup: true);
                if (Ignite51Contracts.ContainsForbiddenDismCleanupFlag(psi.ArgumentList))
                {
                    _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Blocked, "/ResetBase proibido (AC125).");
                    return new ComponentStoreOperationReport(
                        "storage.component.cleanup", MaintenanceJobState.Blocked, -1, false, "N/D",
                        "Bloqueado: /ResetBase é estritamente proibido (AC125).");
                }

                var proc = await _runner(psi, TimeSpan.FromMinutes(20), ct);
                var state = proc.TimedOut
                    ? MaintenanceJobState.Inconclusive
                    : proc.ExitCode == 0
                        ? MaintenanceJobState.CompletedVerified
                        : proc.ExitCode == 3010
                            ? MaintenanceJobState.AwaitingReboot
                            : proc.ExitCode == 740
                                ? MaintenanceJobState.Blocked
                                : MaintenanceJobState.Failed;

                string summary = state switch
                {
                    MaintenanceJobState.CompletedVerified =>
                        "DISM /StartComponentCleanup concluído com sucesso (sem /ResetBase — capacidade de reversão preservada).",
                    MaintenanceJobState.AwaitingReboot =>
                        "DISM /StartComponentCleanup concluído (código 3010) — reinicialização recomendada.",
                    MaintenanceJobState.Inconclusive =>
                        "DISM /StartComponentCleanup excedeu o tempo de acompanhamento; TrustedInstaller preservado.",
                    _ => $"DISM /StartComponentCleanup retornou código {proc.ExitCode}."
                };

                _queue.CompleteJob(lockAttempt.Job, state, summary, state == MaintenanceJobState.CompletedVerified ? 100 : null);
                return new ComponentStoreOperationReport("storage.component.cleanup", state, proc.ExitCode, false, state.ToString(), summary);
            }
            catch (Exception ex)
            {
                _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Failed, $"Exceção em StartComponentCleanup: {ex.Message}");
                throw;
            }
        }
    }

    private static async Task<RepairProcessResult> RunDismComponentProcessAsync(
        ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct)
    {
        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Falha ao iniciar dism.exe.");
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);

        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(linked.Token);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(linked.Token);
        try
        {
            await proc.WaitForExitAsync(linked.Token);
            string[] streams = await Task.WhenAll(outTask, errTask);
            int code = proc.ExitCode;
            proc.Dispose();
            return new RepairProcessResult(code, streams[0], streams[1], false);
        }
        catch (OperationCanceledException)
        {
            _ = outTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            _ = errTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            _ = Task.Run(() => { try { proc.WaitForExit(60000); proc.Dispose(); } catch { } }, CancellationToken.None);
            return new RepairProcessResult(-1, string.Empty, string.Empty, true);
        }
    }
}
