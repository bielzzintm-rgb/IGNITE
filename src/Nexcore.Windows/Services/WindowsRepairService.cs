using System.Diagnostics;
using System.Text;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record RepairProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut);

public sealed record CbsCorrelationResult(bool HasUnrepairableEntries, int RecentSrLineCount, string Summary);

public sealed record WindowsRepairOperationReport(
    string ActionId,
    string StepName,
    bool IsReadOnlyDiagnostic,
    MaintenanceJobState State,
    int ExitCode,
    bool IntegrityIssuesDetected,
    bool RepairVerified,
    bool RebootRecommended,
    string CbsLogCorrelation,
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    string Summary);

/// <summary>
/// Windows system integrity verification &amp; ordered repair service (F28; AC119-AC121, AC148).
/// HARDENED (H-04, M-03, L-03):
/// - Captures CBS.log byte offset BEFORE execution so ONLY newly appended [SR] entries are correlated (structured bool, never English/PT mismatch!).
/// - Sets StandardOutputEncoding = Encoding.Unicode for sfc.exe so accented pt-BR text decodes losslessly.
/// - RepairVerified is true ONLY when !isReadOnly &amp;&amp; !rebootReq (ExitCode == 3010 keeps SFC blocked until reboot!).
/// - Derives DISM verification from the LATEST integrity-verified maintenance_jobs entry (not stale .Any()).
/// - Excludes negated "no reboot required" / "não requer reinicialização" phrases; completes job on exception; never kills TrustedInstaller.
/// </summary>
public sealed class WindowsRepairService
{
    private readonly MaintenanceQueueService _queue;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>> _runner;
    private readonly string _cbsLogPath;

    public WindowsRepairService(
        MaintenanceQueueService queue,
        Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>>? runner = null,
        string? cbsLogPath = null)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _runner = runner ?? RunSystemToolNoKillServicingAsync;
        _cbsLogPath = string.IsNullOrWhiteSpace(cbsLogPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Logs", "CBS", "CBS.log")
            : cbsLogPath;
    }

    public static ProcessStartInfo BuildFixedCommand(string actionId)
    {
        string sys32 = Environment.SystemDirectory;
        string dism = Path.Combine(sys32, "dism.exe");
        string sfc = Path.Combine(sys32, "sfc.exe");

        return actionId.ToLowerInvariant() switch
        {
            "repair.dism.check" => CreatePsi(dism, unicodeOutput: false, "/Online", "/Cleanup-Image", "/CheckHealth"),
            "repair.dism.scan" => CreatePsi(dism, unicodeOutput: false, "/Online", "/Cleanup-Image", "/ScanHealth"),
            "repair.dism.restore" => CreatePsi(dism, unicodeOutput: false, "/Online", "/Cleanup-Image", "/RestoreHealth"),
            "repair.sfc.verify" => CreatePsi(sfc, unicodeOutput: true, "/verifyonly"),
            "repair.sfc.repair" => CreatePsi(sfc, unicodeOutput: true, "/scannow"),
            _ => throw new ArgumentException($"Ação de reparo não permitida na allowlist fixa: {actionId}", nameof(actionId))
        };
    }

    public Task<WindowsRepairOperationReport> RunDismCheckHealthAsync(
        bool authorized, bool severeInfectionActive = false, CancellationToken ct = default) =>
        ExecuteRepairStepAsync("repair.dism.check", "DISM CheckHealth (somente leitura)", true, authorized, dismAlreadyVerified: true, severeInfectionActive, ct);

    public Task<WindowsRepairOperationReport> RunDismScanHealthAsync(
        bool authorized, bool severeInfectionActive = false, CancellationToken ct = default) =>
        ExecuteRepairStepAsync("repair.dism.scan", "DISM ScanHealth (somente leitura)", true, authorized, dismAlreadyVerified: true, severeInfectionActive, ct);

    public Task<WindowsRepairOperationReport> RunSfcVerifyOnlyAsync(
        bool authorized, bool severeInfectionActive = false, CancellationToken ct = default) =>
        ExecuteRepairStepAsync("repair.sfc.verify", "SFC /verifyonly (somente leitura)", true, authorized, dismAlreadyVerified: true, severeInfectionActive, ct);

    public Task<WindowsRepairOperationReport> RunDismRestoreHealthAsync(
        bool explicitR2Consent, bool severeInfectionActive = false, CancellationToken ct = default) =>
        ExecuteRepairStepAsync("repair.dism.restore", "DISM RestoreHealth (R2)", false, explicitR2Consent, dismAlreadyVerified: true, severeInfectionActive, ct);

    /// <summary>
    /// Checks whether the LATEST integrity-verified repair.dism.restore job completed cleanly (not AwaitingReboot/Failed, H-04).
    /// </summary>
    public bool IsLatestDismRestoreVerified(TimeSpan? maxAge = null)
    {
        var window = maxAge ?? TimeSpan.FromHours(24);
        var latest = _queue.GetRecentJobs(100)
            .Where(j => j.ActionId.Equals("repair.dism.restore", StringComparison.OrdinalIgnoreCase) && j.VerifyIntegrity())
            .OrderByDescending(j => j.UpdatedUtc)
            .FirstOrDefault();

        return latest is not null
            && latest.State == MaintenanceJobState.CompletedVerified
            && (DateTimeOffset.UtcNow - latest.UpdatedUtc) <= window;
    }

    /// <summary>
    /// Executes SFC /scannow repair ONLY after DISM RestoreHealth has been verified in the persistent journal (H-04, AC120, AC148).
    /// </summary>
    public Task<WindowsRepairOperationReport> RunSfcRepairAfterDismAsync(
        bool dismVerifiedHint,
        bool explicitR2Consent,
        bool severeInfectionActive = false,
        CancellationToken ct = default)
    {
        bool journalDismOk = dismVerifiedHint && IsLatestDismRestoreVerified();
        string nextStep = Ignite51Contracts.EvaluateRepairNextStep(journalDismOk, explicitR2Consent && !severeInfectionActive);
        if (!string.Equals(nextStep, "sfc", StringComparison.Ordinal))
        {
            var now = DateTimeOffset.UtcNow;
            string reason = !journalDismOk
                ? "SFC /scannow bloqueado: a ordem oficial exige o último DISM RestoreHealth concluído e verificado (sem reboot pendente) no journal antes do reparo SFC (AC120, AC148)."
                : severeInfectionActive
                    ? "SFC /scannow bloqueado enquanto houver infecção ativa/grave sinalizada."
                    : "SFC /scannow requer consentimento R2 explícito.";
            return Task.FromResult(new WindowsRepairOperationReport(
                "repair.sfc.repair", "SFC /scannow (R2)", false,
                MaintenanceJobState.Blocked, -1, false, false, false,
                "Etapa bloqueada antes da execução.", now, now, reason));
        }

        return ExecuteRepairStepAsync("repair.sfc.repair", "SFC /scannow (R2)", false, explicitR2Consent, dismAlreadyVerified: true, severeInfectionActive, ct);
    }

    private async Task<WindowsRepairOperationReport> ExecuteRepairStepAsync(
        string actionId, string stepName, bool isReadOnly, bool authorized,
        bool dismAlreadyVerified, bool severeInfectionActive, CancellationToken ct)
    {
        var started = DateTimeOffset.UtcNow;
        if (!dismAlreadyVerified)
        {
            return new WindowsRepairOperationReport(
                actionId, stepName, isReadOnly, MaintenanceJobState.Blocked, -1, false, false, false,
                "DISM não verificado.", started, DateTimeOffset.UtcNow, "Etapa bloqueada: pré-requisito DISM não satisfeito.");
        }

        var lockAttempt = _queue.TryAcquireHeavyJob(
            jobKind: "WindowsRepair", actionId: actionId, scope: "Windows Online Image",
            manual: true, authorized: authorized, duringBoot: false, inOneClick: false,
            severeInfectionActive: severeInfectionActive);

        if (!lockAttempt.Acquired || lockAttempt.Job is null || lockAttempt.LockLease is null)
        {
            return new WindowsRepairOperationReport(
                actionId, stepName, isReadOnly, MaintenanceJobState.Blocked, -1, false, false, false,
                "Fila exclusiva bloqueou a execução.", started, DateTimeOffset.UtcNow, lockAttempt.Summary);
        }

        using (lockAttempt.LockLease)
        {
            try
            {
                // H-04 fix: capture CBS.log length BEFORE running tool so we correlate ONLY newly appended entries!
                long cbsStartOffset = TryGetFileLengthSafe(_cbsLogPath);
                var psi = BuildFixedCommand(actionId);
                var proc = await _runner(psi, TimeSpan.FromMinutes(25), ct);
                var cbs = ReadAppendedCbsSrCorrelation(_cbsLogPath, cbsStartOffset, started);
                var parsed = InterpretOutput(actionId, stepName, isReadOnly, proc, cbs, started, DateTimeOffset.UtcNow);
                _queue.CompleteJob(lockAttempt.Job, parsed.State, parsed.Summary, parsed.State == MaintenanceJobState.CompletedVerified ? 100 : null);
                return parsed;
            }
            catch (Exception ex)
            {
                _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Failed, $"Exceção durante {stepName}: {ex.Message}");
                throw;
            }
        }
    }

    /// <summary>
    /// Multilingual-tolerant interpreter combining exit code, UTF-16-safe output, and structured CBS [SR] correlation (H-04, L-03, AC121).
    /// </summary>
    public static WindowsRepairOperationReport InterpretOutput(
        string actionId, string stepName, bool isReadOnly, RepairProcessResult proc,
        CbsCorrelationResult cbs, DateTimeOffset startedUtc, DateTimeOffset finishedUtc)
    {
        string text = CleanNullBytes((proc.StdOut ?? string.Empty) + "\n" + (proc.StdErr ?? string.Empty));
        bool negatedReboot = text.Contains("no reboot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("not require a reboot", StringComparison.OrdinalIgnoreCase)
            || text.Contains("não requer reinic", StringComparison.OrdinalIgnoreCase)
            || text.Contains("sem reinic", StringComparison.OrdinalIgnoreCase);

        bool rebootReq = proc.ExitCode == 3010
            || (!negatedReboot && (text.Contains("reboot is required", StringComparison.OrdinalIgnoreCase)
                                || text.Contains("restart the computer", StringComparison.OrdinalIgnoreCase)
                                || text.Contains("reinicialização é necessária", StringComparison.OrdinalIgnoreCase)
                                || text.Contains("reinicie o computador", StringComparison.OrdinalIgnoreCase)));

        if (proc.TimedOut)
        {
            return new WindowsRepairOperationReport(
                actionId, stepName, isReadOnly, MaintenanceJobState.Inconclusive, proc.ExitCode,
                false, false, rebootReq, cbs.Summary, startedUtc, finishedUtc,
                $"{stepName} excedeu a janela de acompanhamento. O serviço TrustedInstaller não foi encerrado à força; verifique o log CBS/DISM.");
        }

        if (proc.ExitCode == 740 || (text.Contains("eleva", StringComparison.OrdinalIgnoreCase) && proc.ExitCode != 0))
        {
            return new WindowsRepairOperationReport(
                actionId, stepName, isReadOnly, MaintenanceJobState.Blocked, proc.ExitCode,
                false, false, false, cbs.Summary, startedUtc, finishedUtc,
                $"{stepName} requer privilégios administrativos (UAC) para acesso ao servicing do Windows.");
        }

        bool corruptionMentioned =
            text.Contains("repairable", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("reparável", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("found corrupt", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("encontrou arquivos corrompidos", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("violations", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("violações", StringComparison.OrdinalIgnoreCase) ||
            cbs.HasUnrepairableEntries;

        bool unableToRepair =
            text.Contains("unable to fix", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("não pôde corrigir", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("source files could not be found", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("arquivos de origem não foram encontrados", StringComparison.OrdinalIgnoreCase) ||
            cbs.HasUnrepairableEntries;

        if (proc.ExitCode is 0 or 3010 && !unableToRepair)
        {
            var state = rebootReq ? MaintenanceJobState.AwaitingReboot : MaintenanceJobState.CompletedVerified;
            // H-04 fix: ExitCode 3010 (AwaitingReboot) is NOT RepairVerified until reboot + recheck!
            bool repaired = !isReadOnly && !rebootReq;
            string summary = isReadOnly
                ? corruptionMentioned
                    ? $"{stepName} concluído (código {proc.ExitCode}): possíveis inconsistências detectadas. Execute DISM RestoreHealth seguido de SFC /scannow."
                    : $"{stepName} concluído (código {proc.ExitCode}) sem inconsistências reportadas. {cbs.Summary}"
                : rebootReq
                    ? $"{stepName} concluído (código {proc.ExitCode}) — reinicialização obrigatória antes de prosseguir para SFC /scannow. {cbs.Summary}"
                    : $"{stepName} concluído e verificado (código {proc.ExitCode}). {cbs.Summary}";

            return new WindowsRepairOperationReport(
                actionId, stepName, isReadOnly, state, proc.ExitCode,
                corruptionMentioned, repaired, rebootReq, cbs.Summary, startedUtc, finishedUtc, summary);
        }

        var failState = unableToRepair ? MaintenanceJobState.Partial : MaintenanceJobState.Failed;
        string failSummary = unableToRepair
            ? $"{stepName} retornou reparo incompleto/fonte oficial ausente (código {proc.ExitCode}). Não prossiga com reparo indiscriminado; consulte CBS/DISM."
            : $"{stepName} falhou (código {proc.ExitCode}). {cbs.Summary}";

        return new WindowsRepairOperationReport(
            actionId, stepName, isReadOnly, failState, proc.ExitCode,
            true, false, rebootReq, cbs.Summary, startedUtc, finishedUtc, failSummary);
    }

    public static CbsCorrelationResult ReadAppendedCbsSrCorrelation(string cbsLogPath, long startOffset, DateTimeOffset sinceUtc)
    {
        try
        {
            if (!File.Exists(cbsLogPath)) return new CbsCorrelationResult(false, 0, "CBS.log não encontrado neste ambiente.");
            using var fs = new FileStream(cbsLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long effectiveStart = startOffset > 0 && startOffset <= fs.Length ? startOffset : Math.Max(0, fs.Length - 64 * 1024);
            long bytesToRead = Math.Min(fs.Length - effectiveStart, 256 * 1024);
            if (bytesToRead <= 0)
            {
                return new CbsCorrelationResult(false, 0, $"Nenhuma nova entrada CBS gravada após {sinceUtc:HH:mm:ss} UTC.");
            }
            fs.Seek(fs.Length - bytesToRead, SeekOrigin.Begin);
            using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            string appended = sr.ReadToEnd();
            var srLines = appended.Split('\n')
                .Where(l => l.Contains("[SR]", StringComparison.Ordinal))
                .ToList();
            if (srLines.Count == 0)
            {
                return new CbsCorrelationResult(false, 0, $"Sem novas entradas [SR] no CBS.log desde {sinceUtc:HH:mm:ss} UTC.");
            }
            bool hasUnrepairable = srLines.Any(l =>
                l.Contains("Cannot repair", StringComparison.OrdinalIgnoreCase) ||
                l.Contains("Could not reproject", StringComparison.OrdinalIgnoreCase));
            string summary = hasUnrepairable
                ? $"CBS [SR] registrou itens não reparáveis ({srLines.Count} linha(s) na execução)."
                : $"CBS [SR] correlacionado ({srLines.Count} nova(s) entrada(s); janela {sinceUtc:HH:mm:ss} UTC).";
            return new CbsCorrelationResult(hasUnrepairable, srLines.Count, summary);
        }
        catch (Exception ex)
        {
            return new CbsCorrelationResult(false, 0, $"CBS.log inacessível nesta sessão ({ex.GetType().Name}).");
        }
    }

    private static long TryGetFileLengthSafe(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
    }

    private static ProcessStartInfo CreatePsi(string fileName, bool unicodeOutput, params string[] args)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (unicodeOutput)
        {
            psi.StandardOutputEncoding = Encoding.Unicode;
            psi.StandardErrorEncoding = Encoding.Unicode;
        }
        foreach (string arg in args) psi.ArgumentList.Add(arg);
        return psi;
    }

    private static string CleanNullBytes(string raw) =>
        raw.Contains('\0') ? raw.Replace("\0", string.Empty, StringComparison.Ordinal) : raw;

    private static async Task<RepairProcessResult> RunSystemToolNoKillServicingAsync(
        ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct)
    {
        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Falha ao iniciar ferramenta oficial: {psi.FileName}");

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
            return new RepairProcessResult(code, streams[0], streams[1], TimedOut: false);
        }
        catch (OperationCanceledException)
        {
            // NEVER kill TrustedInstaller / DISM servicing stack abruptly (AC121)
            // L-03: observe cancelled pipe tasks cleanly and dispose process handle only after exit in background
            _ = outTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            _ = errTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            _ = Task.Run(() => { try { proc.WaitForExit(60000); proc.Dispose(); } catch { } }, CancellationToken.None);
            string partialOut = outTask.IsCompletedSuccessfully ? outTask.Result : string.Empty;
            string partialErr = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;
            return new RepairProcessResult(-1, partialOut, partialErr, TimedOut: true);
        }
    }
}
