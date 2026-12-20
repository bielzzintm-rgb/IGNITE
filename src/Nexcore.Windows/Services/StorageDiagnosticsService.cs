using System.Diagnostics;
using System.Management;
using System.Text.RegularExpressions;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record PhysicalDiskHealthItem(
    string DeviceId,
    string FriendlyName,
    string MediaType,
    string BusType,
    double SizeGb,
    string HealthStatus,
    string OperationalStatus,
    int? TemperatureCelsius,
    int? WearPercent,
    long? ReadErrorsTotal,
    long? WriteErrorsTotal,
    long? PowerOnHours,
    bool SuspectedPhysicalFailure,
    string Source,
    string Recommendation)
{
    public string TemperatureText => TemperatureCelsius.HasValue ? $"{TemperatureCelsius.Value} °C" : "N/D";
    public string WearText => WearPercent.HasValue ? $"{WearPercent.Value}%" : "N/D";
    public string ReadErrorsText => ReadErrorsTotal.HasValue ? ReadErrorsTotal.Value.ToString() : "N/D";
    public string PowerOnHoursText => PowerOnHours.HasValue ? $"{PowerOnHours.Value:N0} h" : "N/D";
}

public sealed record LocalVolumeInfo(
    string DriveLetter,
    string Label,
    string FileSystem,
    string DriveTypeName,
    double TotalGb,
    double FreeGb,
    bool EligibleForNtfsChkdskScan,
    string ScopeNote);

public sealed record StorageDiagnosticsSnapshot(
    DateTimeOffset CapturedUtc,
    IReadOnlyList<PhysicalDiskHealthItem> PhysicalDisks,
    IReadOnlyList<LocalVolumeInfo> Volumes,
    bool AnyPhysicalFailureSuspected,
    string BackupWarningText,
    string Summary);

public sealed record ChkdskExecutionReport(
    string DriveLetter,
    string ActionId,
    MaintenanceJobState State,
    int ExitCode,
    bool ErrorsFound,
    bool RebootRequired,
    string Summary);

/// <summary>
/// Native SSD/HDD/NVMe health diagnostics (WMI ROOT\Microsoft\Windows\Storage, zero kernel drivers)
/// and controlled NTFS CHKDSK scanner/repair preview (F29; AC122, AC123).
/// HARDENED (H-05, M-03, L-03):
/// - Uses ManagementObject.GetRelated("MSFT_StorageReliabilityCounter") per physical disk so real Windows 10/11
///   SSD/HDD temperatures, PowerOnHours, Wear, and Read/Write Errors actually populate instead of returning 0 rows!
/// - Treats Wear == 0 on HDDs (MediaType == 3) honestly as N/D.
/// - Checks ALL OperationalStatus entries for Degraded (3), Predictive Failure (5), and Error (6).
/// - Probes physical disk health internally inside RunOnlineNtfsScanAsync (never trusts caller boolean alone).
/// - Maps errorsFound to Partial even on exit 0; sets RebootRequired only on exit code 3; completes job on exception.
/// </summary>
public sealed class StorageDiagnosticsService
{
    private static readonly Regex DriveLetterRegex = new(@"\A[A-Za-z]:\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly MaintenanceQueueService _queue;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>> _runner;

    public StorageDiagnosticsService(
        MaintenanceQueueService queue,
        Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<RepairProcessResult>>? runner = null)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _runner = runner ?? RunChkdskProcessAsync;
    }

    public StorageDiagnosticsSnapshot InspectStorageHealth()
    {
        var disks = QueryPhysicalDisksWithReliability();
        var volumes = EnumerateLocalVolumes();

        bool anyFailure = disks.Any(d => d.SuspectedPhysicalFailure);
        string warning = anyFailure
            ? "ALERTA: indícios de falha física ou desgaste elevado detectados em pelo menos um disco. Priorize BACKUP imediato e evite reparos pesados sem avaliação técnica."
            : "Falha física suspeita: priorize backup antes de qualquer correção de sistema de arquivos. Sensores não expostos pelo controlador aparecem como N/D.";

        string summary = disks.Count == 0
            ? $"Nenhum disco físico retornado via WMI Storage nesta sessão ({volumes.Count} volume(s) local(is)). Sensores exibidos como N/D."
            : $"{disks.Count} disco(s) físico(s) e {volumes.Count} volume(s) inspecionados via API nativa do Windows (sem driver de kernel).";

        return new StorageDiagnosticsSnapshot(
            DateTimeOffset.UtcNow, disks, volumes, anyFailure, warning, summary);
    }

    public static (bool Valid, string? NormalizedDrive, string Reason) ValidateLocalNtfsVolume(string? rawDrive)
    {
        if (string.IsNullOrWhiteSpace(rawDrive))
            return (false, null, "Letra de volume não informada.");

        string trimmed = rawDrive.Trim().TrimEnd('\\', '/');
        if (!DriveLetterRegex.IsMatch(trimmed))
            return (false, null, "Somente letra de volume local válida (ex.: C:) é aceita.");

        string upper = trimmed.ToUpperInvariant();
        try
        {
            var di = new DriveInfo(upper + "\\");
            if (!di.IsReady) return (false, null, $"Volume {upper} não está pronto.");
            if (di.DriveType != DriveType.Fixed) return (false, null, $"Volume {upper} ({di.DriveType}) não é um disco fixo local elegível.");
            if (!string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                return (false, null, $"CHKDSK /scan exige sistema de arquivos NTFS (atual: {di.DriveFormat}).");
            return (true, upper, $"Volume NTFS local {upper} validado.");
        }
        catch (Exception ex)
        {
            return (false, null, $"Falha ao inspecionar volume {upper}: {ex.Message}");
        }
    }

    public static ProcessStartInfo BuildOnlineNtfsScanCommand(string validatedDriveLetter)
    {
        if (!DriveLetterRegex.IsMatch(validatedDriveLetter))
            throw new ArgumentException("Volume inválido para CHKDSK /scan.", nameof(validatedDriveLetter));

        string chkdsk = Path.Combine(Environment.SystemDirectory, "chkdsk.exe");
        var psi = new ProcessStartInfo(chkdsk)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(validatedDriveLetter.ToUpperInvariant());
        psi.ArgumentList.Add("/scan");
        return psi;
    }

    public async Task<ChkdskExecutionReport> RunOnlineNtfsScanAsync(
        string driveLetter,
        bool explicitR2Consent,
        bool suspectedPhysicalFailureHint = false,
        CancellationToken ct = default)
    {
        // H-05 fix: probe real physical disk health internally instead of trusting caller boolean alone
        bool physicalRisk = suspectedPhysicalFailureHint || InspectStorageHealth().AnyPhysicalFailureSuspected;
        if (physicalRisk)
        {
            return new ChkdskExecutionReport(
                driveLetter, "storage.disk.scan", MaintenanceJobState.Blocked, -1, false, false,
                "CHKDSK bloqueado: há suspeita de falha física no disco. Faça backup primeiro antes de executar operações pesadas de disco (AC123).");
        }

        var (valid, normalized, reason) = ValidateLocalNtfsVolume(driveLetter);
        if (!valid || normalized is null)
        {
            return new ChkdskExecutionReport(
                driveLetter, "storage.disk.scan", MaintenanceJobState.Blocked, -1, false, false, reason);
        }

        var lockAttempt = _queue.TryAcquireHeavyJob(
            jobKind: "ChkdskOnlineScan", actionId: "storage.disk.scan", scope: normalized,
            manual: true, authorized: explicitR2Consent);

        if (!lockAttempt.Acquired || lockAttempt.Job is null || lockAttempt.LockLease is null)
        {
            return new ChkdskExecutionReport(
                normalized, "storage.disk.scan", MaintenanceJobState.Blocked, -1, false, false, lockAttempt.Summary);
        }

        using (lockAttempt.LockLease)
        {
            try
            {
                var psi = BuildOnlineNtfsScanCommand(normalized);
                var proc = await _runner(psi, TimeSpan.FromMinutes(15), ct);

                bool errorsFound = proc.ExitCode is 2 or 3
                    || (proc.StdOut ?? string.Empty).Contains("found problems", StringComparison.OrdinalIgnoreCase)
                    || (proc.StdOut ?? string.Empty).Contains("encontrou problemas", StringComparison.OrdinalIgnoreCase);

                // L-03 fix: errorsFound NEVER reports CompletedVerified; RebootRequired only on exit code 3
                var state = proc.TimedOut
                    ? MaintenanceJobState.Inconclusive
                    : errorsFound
                        ? MaintenanceJobState.Partial
                        : proc.ExitCode == 0
                            ? MaintenanceJobState.CompletedVerified
                            : MaintenanceJobState.Failed;

                bool rebootReq = proc.ExitCode == 3;
                string summary = state switch
                {
                    MaintenanceJobState.CompletedVerified =>
                        $"CHKDSK {normalized} /scan concluído (código 0) sem erros críticos reportados no volume NTFS.",
                    MaintenanceJobState.Partial =>
                        $"CHKDSK {normalized} /scan detectou inconsistências (código {proc.ExitCode}). Recomendado backup antes de agendar reparo offline (/f).",
                    MaintenanceJobState.Inconclusive =>
                        $"CHKDSK {normalized} /scan inconclusivo ou tempo excedido (código {proc.ExitCode}).",
                    _ =>
                        $"CHKDSK {normalized} /scan não pôde concluir (código {proc.ExitCode}; pode exigir elevação administrativa)."
                };

                _queue.CompleteJob(lockAttempt.Job, state, summary, state == MaintenanceJobState.CompletedVerified ? 100 : null);
                return new ChkdskExecutionReport(normalized, "storage.disk.scan", state, proc.ExitCode, errorsFound, rebootReq, summary);
            }
            catch (Exception ex)
            {
                _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Failed, $"Exceção em CHKDSK {normalized}: {ex.Message}");
                throw;
            }
        }
    }

    /// <summary>
    /// H-05 fix: traverses MSFT_PhysicalDisk -> GetRelated("MSFT_StorageReliabilityCounter")
    /// which returns LIVE Windows 10/11 temperatures, power-on hours, wear, and error counts!
    /// </summary>
    private static List<PhysicalDiskHealthItem> QueryPhysicalDisksWithReliability()
    {
        var list = new List<PhysicalDiskHealthItem>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT * FROM MSFT_PhysicalDisk");
            using var results = searcher.Get();
            foreach (ManagementObject obj in results)
            {
                using (obj)
                {
                    string id = obj["DeviceId"]?.ToString() ?? list.Count.ToString();
                    string name = obj["FriendlyName"]?.ToString()?.Trim() ?? $"Disco físico {id}";
                    ushort mediaRaw = obj["MediaType"] is not null ? Convert.ToUInt16(obj["MediaType"]) : (ushort)0;
                    ushort busRaw = obj["BusType"] is not null ? Convert.ToUInt16(obj["BusType"]) : (ushort)0;
                    ulong sizeBytes = obj["Size"] is not null ? Convert.ToUInt64(obj["Size"]) : 0UL;
                    ushort healthRaw = obj["HealthStatus"] is not null ? Convert.ToUInt16(obj["HealthStatus"]) : (ushort)5;

                    string mediaType = mediaRaw switch
                    {
                        3 => "HDD",
                        4 => "SSD",
                        5 => "SCM",
                        _ => "N/D"
                    };

                    string busType = busRaw switch
                    {
                        7 => "USB",
                        8 => "RAID",
                        10 => "SAS",
                        11 => "SATA",
                        17 => "NVMe",
                        _ => $"Bus {busRaw}"
                    };

                    string health = healthRaw switch
                    {
                        0 => "Saudável (Windows Storage)",
                        1 => "Atenção (Warning)",
                        2 => "Crítico / Não saudável",
                        _ => "Desconhecido (N/D)"
                    };

                    // H-05 fix: inspect ALL OperationalStatus codes for Degraded (3), Predictive Failure (5), Error (6)
                    bool opDegraded = false;
                    string opStatus = "N/D";
                    if (obj["OperationalStatus"] is ushort[] ops && ops.Length > 0)
                    {
                        opDegraded = ops.Any(c => c is 3 or 5 or 6 or 10);
                        opStatus = string.Join(", ", ops.Select(c => c switch
                        {
                            2 => "OK",
                            3 => "Degradado",
                            5 => "Falha preditiva",
                            6 => "Erro",
                            11 => "Em serviço",
                            _ => $"Código {c}"
                        }));
                    }

                    int? temp = null, wear = null;
                    long? readErr = null, writeErr = null, hours = null;
                    try
                    {
                        using var relColl = obj.GetRelated("MSFT_StorageReliabilityCounter");
                        foreach (ManagementBaseObject rel in relColl)
                        {
                            using (rel)
                            {
                                int? rawTemp = TryReadNullableInt(rel["Temperature"]);
                                if (rawTemp is > 0 and <= 150) temp = rawTemp;

                                int? rawWear = TryReadNullableInt(rel["Wear"]);
                                // H-05 fix: HDDs (MediaType == 3) do not have flash wear; treat 0 as N/D on HDD
                                if (rawWear.HasValue && (mediaRaw != 3 || rawWear.Value > 0))
                                    wear = rawWear;

                                readErr = TryReadNullableLong(rel["ReadErrorsTotal"]);
                                writeErr = TryReadNullableLong(rel["WriteErrorsTotal"]);
                                long? rawHours = TryReadNullableLong(rel["PowerOnHours"]);
                                if (rawHours is > 0) hours = rawHours;
                                break;
                            }
                        }
                    }
                    catch { /* fallback honestly to N/D if association restricted */ }

                    bool suspectedFailure = healthRaw is 1 or 2 || opDegraded
                        || (wear.HasValue && wear.Value >= 90)
                        || (readErr.HasValue && readErr.Value > 0)
                        || (writeErr.HasValue && writeErr.Value > 0);

                    string recommendation = suspectedFailure
                        ? "PRIORIZE BACKUP IMEDIATO — indícios de degradação ou erros de leitura/escrita; não execute correções pesadas."
                        : temp is null && wear is null && hours is null
                            ? "Telemetria SMART parcial/indisponível pelo controlador atual (exibido como N/D)."
                            : $"Sem alertas críticos reportados (horas ligadas: {(hours.HasValue ? $"{hours.Value:N0} h" : "N/D")}; mantenha backups periódicos).";

                    list.Add(new PhysicalDiskHealthItem(
                        id, name, mediaType, busType,
                        Math.Round(sizeBytes / (1024.0 * 1024.0 * 1024.0), 1),
                        health, opStatus,
                        temp, wear, readErr, writeErr, hours,
                        suspectedFailure,
                        @"WMI root\Microsoft\Windows\Storage (GetRelated)",
                        recommendation));
                }
            }
        }
        catch { /* Return empty honestly if WMI Storage namespace unavailable */ }
        return list;
    }

    private static List<LocalVolumeInfo> EnumerateLocalVolumes()
    {
        var list = new List<LocalVolumeInfo>();
        try
        {
            foreach (var di in DriveInfo.GetDrives())
            {
                if (!di.IsReady) continue;
                string letter = di.Name.TrimEnd('\\');
                bool eligible = di.DriveType == DriveType.Fixed
                    && string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase);
                string note = eligible
                    ? "NTFS local — elegível para CHKDSK /scan mediante confirmação R2"
                    : $"Não elegível para CHKDSK /scan ({di.DriveType} / {di.DriveFormat})";
                list.Add(new LocalVolumeInfo(
                    letter,
                    string.IsNullOrWhiteSpace(di.VolumeLabel) ? "Volume local" : di.VolumeLabel,
                    di.DriveFormat, di.DriveType.ToString(),
                    Math.Round(di.TotalSize / (1024.0 * 1024.0 * 1024.0), 1),
                    Math.Round(di.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0), 1),
                    eligible, note));
            }
        }
        catch { /* ignore */ }
        return list;
    }

    private static int? TryReadNullableInt(object? raw)
    {
        if (raw is null) return null;
        try { return Convert.ToInt32(raw); } catch { return null; }
    }

    private static long? TryReadNullableLong(object? raw)
    {
        if (raw is null) return null;
        try { return Convert.ToInt64(raw); } catch { return null; }
    }

    private static async Task<RepairProcessResult> RunChkdskProcessAsync(
        ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct)
    {
        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("Falha ao iniciar chkdsk.exe.");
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
            _ = Task.Run(() => { try { proc.WaitForExit(30000); proc.Dispose(); } catch { } }, CancellationToken.None);
            return new RepairProcessResult(-1, string.Empty, string.Empty, true);
        }
    }
}
