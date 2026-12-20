using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Nexcore.Core.Contracts;

namespace Nexcore.Windows.Services;

public sealed record ResidentAvProductInfo(
    string DisplayName,
    string InstanceGuid,
    bool IsEnabled,
    bool DefinitionsUpToDate,
    uint RawProductState,
    string Source);

public sealed record DefenderStatusSnapshot(
    bool Present,
    bool ServiceRunning,
    bool? RealTimeProtectionEnabled,
    bool? IsTamperProtected,
    bool? AmRunningModePassive,
    string? AntivirusSignatureVersion,
    DateTimeOffset? AntivirusSignatureLastUpdatedUtc,
    string? EngineVersion,
    string StatusLabel,
    string Source,
    string? DiagnosticNote);

public sealed record SecurityCenterInventory(
    DateTimeOffset CapturedUtc,
    string WscHealthStatus,
    bool WscApiAvailable,
    IReadOnlyList<ResidentAvProductInfo> ResidentAntivirusProducts,
    DefenderStatusSnapshot Defender,
    bool AnotherPrimaryAvDetected,
    string OverallResidentSummary);

public sealed record DefenderThreatHistoryItem(
    string ThreatId,
    string ThreatName,
    string ActionSuccess,
    string InitialDetectionTimeUtc,
    string ResourcesSummary);

public sealed record OfflineScanPreflightReport(
    bool Eligible,
    bool DefenderAvailable,
    bool WinReEnabled,
    string BitLockerState,
    bool RequiresUserBitLockerKeyReminder,
    IReadOnlyList<string> BlockingReasons,
    string Summary);

/// <summary>
/// Read-only Windows Security Center (WSC) &amp; optional Microsoft Defender adapter (F26, F27; AC112, AC118, AC131, AC132).
/// STRICT INVARIANTS:
/// - NEVER registers IGNITE in WSC.
/// - NEVER disables, modifies, or overrides Windows Defender, third-party AV, Tamper Protection, Firewall, or Exclusions.
/// - NEVER treats unavailable/unknown WSC/WMI responses as "Protegido".
/// - NEVER collects or logs BitLocker recovery keys.
/// </summary>
public sealed class SecurityCenterProbeService
{
    private const uint WSC_SECURITY_PROVIDER_ANTIVIRUS = 0x4;

    private enum WSC_SECURITY_PROVIDER_HEALTH : uint
    {
        Good = 0,
        NotMonitored = 1,
        Poor = 2,
        Snooze = 3
    }

    [DllImport("wscapi.dll", ExactSpelling = true)]
    private static extern int WscGetSecurityProviderHealth(uint providers, out WSC_SECURITY_PROVIDER_HEALTH health);

    public SecurityCenterInventory InspectSecurityProviders()
    {
        var captured = DateTimeOffset.UtcNow;
        var (wscAvailable, wscStatus) = ProbeWscNativeHealth();
        var residentProducts = ProbeSecurityCenter2Antivirus();
        var defender = ProbeDefenderReadOnly();

        bool anotherPrimary = residentProducts.Any(p =>
            p.IsEnabled &&
            !p.DisplayName.Contains("Windows Defender", StringComparison.OrdinalIgnoreCase) &&
            !p.DisplayName.Contains("Microsoft Defender", StringComparison.OrdinalIgnoreCase));

        string summary;
        if (!wscAvailable && residentProducts.Count == 0 && !defender.Present)
        {
            summary = "Desconhecido — provedores WSC/WMI não responderam nesta sessão (nunca presumido como protegido).";
        }
        else if (residentProducts.Any(p => p.IsEnabled && p.DefinitionsUpToDate))
        {
            string activeNames = string.Join(", ", residentProducts.Where(p => p.IsEnabled).Select(p => p.DisplayName));
            summary = $"Proteção residente reportada pelo Windows: {activeNames} (WSC: {wscStatus}). IGNITE atua apenas como scanner sob demanda complementar.";
        }
        else if (residentProducts.Any(p => p.IsEnabled))
        {
            string activeNames = string.Join(", ", residentProducts.Where(p => p.IsEnabled).Select(p => p.DisplayName));
            summary = $"Atenção — AV residente ativo ({activeNames}), porém com definições pendentes ou estado parcial (WSC: {wscStatus}).";
        }
        else if (defender.ServiceRunning && defender.RealTimeProtectionEnabled == true && defender.AmRunningModePassive != true)
        {
            summary = $"Microsoft Defender ativo (WSC: {wscStatus}). IGNITE permanece independente sob demanda.";
        }
        else
        {
            summary = $"Atenção / Desconhecido — nenhum AV residente confirmado como ativo (WSC: {wscStatus}). O motor independente ClamAV pode operar sob demanda sem depender do Defender.";
        }

        return new SecurityCenterInventory(
            captured,
            wscStatus,
            wscAvailable,
            residentProducts,
            defender,
            anotherPrimary,
            summary);
    }

    private static (bool Available, string Label) ProbeWscNativeHealth()
    {
        try
        {
            int hr = WscGetSecurityProviderHealth(WSC_SECURITY_PROVIDER_ANTIVIRUS, out var health);
            if (hr == 0) // S_OK
            {
                return (true, health switch
                {
                    WSC_SECURITY_PROVIDER_HEALTH.Good => "Bom (WSC)",
                    WSC_SECURITY_PROVIDER_HEALTH.NotMonitored => "Não monitorado (WSC)",
                    WSC_SECURITY_PROVIDER_HEALTH.Poor => "Atenção / Crítico (WSC)",
                    WSC_SECURITY_PROVIDER_HEALTH.Snooze => "Adiado (WSC)",
                    _ => "Desconhecido (WSC)"
                });
            }

            if (hr == 1) // S_FALSE: WSC service not running or status unavailable
            {
                return (false, "Indisponível (WSC S_FALSE — não presumido protegido)");
            }

            return (false, $"Indisponível (HRESULT 0x{hr:X8})");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return (false, "Indisponível (wscapi.dll ausente)");
        }
    }

    private static List<ResidentAvProductInfo> ProbeSecurityCenter2Antivirus()
    {
        var list = new List<ResidentAvProductInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\SecurityCenter2",
                "SELECT displayName, instanceGuid, productState FROM AntiVirusProduct");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    string name = obj["displayName"]?.ToString() ?? "Antivírus desconhecido";
                    string guid = obj["instanceGuid"]?.ToString() ?? string.Empty;
                    uint rawState = obj["productState"] is not null ? Convert.ToUInt32(obj["productState"]) : 0u;
                    var (enabled, upToDate) = DecodeWscProductState(rawState);
                    list.Add(new ResidentAvProductInfo(
                        name, guid, enabled, upToDate, rawState, @"WMI root\SecurityCenter2"));
                }
            }
        }
        catch
        {
            // WMI SecurityCenter2 is unavailable on Windows Server or restricted sessions; report empty cleanly.
        }
        return list;
    }

    /// <summary>
    /// Decodes the Windows SecurityCenter2 productState bitmask:
    /// Byte 1 (0x00FF00): 0x10 or 0x11 => scanner enabled; Byte 0 (0x0000FF): 0x00 => definitions up-to-date.
    /// </summary>
    public static (bool IsEnabled, bool UpToDate) DecodeWscProductState(uint productState)
    {
        uint scannerBits = (productState >> 12) & 0xF;
        uint defBits = (productState >> 4) & 0xF;
        bool enabled = scannerBits is 0x1;
        bool upToDate = defBits == 0x0;
        return (enabled, upToDate);
    }

    public DefenderStatusSnapshot ProbeDefenderReadOnly()
    {
        bool serviceRunning = false;
        bool serviceExists = false;
        try
        {
            using var sc = new ServiceController("WinDefend");
            serviceExists = true;
            serviceRunning = sc.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            serviceExists = false;
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Defender",
                "SELECT RealTimeProtectionEnabled, IsTamperProtected, AMRunningMode, AntivirusSignatureVersion, AntivirusSignatureLastUpdated, AMEngineVersion FROM MSFT_MpComputerStatus");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    bool? rtp = obj["RealTimeProtectionEnabled"] is bool b1 ? b1 : null;
                    bool? tamper = obj["IsTamperProtected"] is bool b2 ? b2 : null;
                    string? mode = obj["AMRunningMode"]?.ToString();
                    bool? passive = mode is not null
                        ? mode.Contains("Passive", StringComparison.OrdinalIgnoreCase)
                        : null;
                    string? sigVer = obj["AntivirusSignatureVersion"]?.ToString();
                    string? engVer = obj["AMEngineVersion"]?.ToString();
                    DateTimeOffset? sigDate = null;
                    if (obj["AntivirusSignatureLastUpdated"] is string dmtf && !string.IsNullOrWhiteSpace(dmtf))
                    {
                        try
                        {
                            sigDate = new DateTimeOffset(ManagementDateTimeConverter.ToDateTime(dmtf).ToUniversalTime());
                        }
                        catch { /* ignore malformed DMTF */ }
                    }

                    string label = !serviceRunning
                        ? "Serviço parado / indisponível"
                        : passive == true
                            ? "Modo passivo (outro AV primário)"
                            : rtp == true
                                ? "Ativo (adaptador opcional)"
                                : "Proteção em tempo real inativa ou gerenciada";

                    return new DefenderStatusSnapshot(
                        Present: true,
                        ServiceRunning: serviceRunning,
                        RealTimeProtectionEnabled: rtp,
                        IsTamperProtected: tamper,
                        AmRunningModePassive: passive,
                        AntivirusSignatureVersion: sigVer,
                        AntivirusSignatureLastUpdatedUtc: sigDate,
                        EngineVersion: engVer,
                        StatusLabel: label,
                        Source: @"WMI root\Microsoft\Windows\Defender",
                        DiagnosticNote: mode is not null ? $"Modo: {mode}" : null);
                }
            }
        }
        catch (Exception ex)
        {
            return new DefenderStatusSnapshot(
                Present: serviceExists,
                ServiceRunning: serviceRunning,
                RealTimeProtectionEnabled: null,
                IsTamperProtected: null,
                AmRunningModePassive: null,
                AntivirusSignatureVersion: null,
                AntivirusSignatureLastUpdatedUtc: null,
                EngineVersion: null,
                StatusLabel: serviceExists ? "Presente (WMI restrito sem elevação)" : "Ausente ou desabilitado",
                Source: "ServiceController + WMI Defender",
                DiagnosticNote: $"Leitura WMI indisponível: {ex.GetType().Name}. O motor ClamAV independente continua utilizável.");
        }

        return new DefenderStatusSnapshot(
            Present: serviceExists,
            ServiceRunning: serviceRunning,
            RealTimeProtectionEnabled: null,
            IsTamperProtected: null,
            AmRunningModePassive: null,
            AntivirusSignatureVersion: null,
            AntivirusSignatureLastUpdatedUtc: null,
            EngineVersion: null,
            StatusLabel: serviceExists ? "Serviço presente sem telemetria WMI" : "Ausente",
            Source: "ServiceController",
            DiagnosticNote: "Microsoft Defender é apenas adaptador opcional; não é exigido para o motor ClamAV.");
    }

    /// <summary>
    /// Reads optional Microsoft Defender threat history (read-only, strictly separated from IGNITE Quarantine Vault).
    /// </summary>
    public IReadOnlyList<DefenderThreatHistoryItem> ReadDefenderThreatHistory(int limit = 25)
    {
        var items = new List<DefenderThreatHistoryItem>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Defender",
                "SELECT ThreatID, ProcessName, ActionSuccess, InitialDetectionTime, Resources FROM MSFT_MpThreatDetection");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    if (items.Count >= Math.Clamp(limit, 1, 100)) break;
                    string id = obj["ThreatID"]?.ToString() ?? "N/D";
                    string proc = obj["ProcessName"]?.ToString() ?? "Detecção Defender";
                    string actionOk = obj["ActionSuccess"] is bool ok ? (ok ? "Remediado pelo Defender" : "Atenção / Pendente") : "Desconhecido";
                    string time = "N/D";
                    if (obj["InitialDetectionTime"] is string dmtf && !string.IsNullOrWhiteSpace(dmtf))
                    {
                        try { time = ManagementDateTimeConverter.ToDateTime(dmtf).ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'"); }
                        catch { time = "N/D"; }
                    }
                    string resSummary = obj["Resources"] is string[] arr && arr.Length > 0
                        ? $"{arr.Length} recurso(s) registrado(s) pelo Defender"
                        : "Detalhes gerenciados pelo Defender";
                    items.Add(new DefenderThreatHistoryItem(id, proc, actionOk, time, resSummary));
                }
            }
        }
        catch
        {
            // Read-only adapter; return empty if Defender WMI is absent or access denied.
        }
        return items;
    }

    /// <summary>
    /// Preflight for optional Microsoft Defender Offline Scan (AC118).
    /// Inspects Defender presence, WinRE availability, and BitLocker protection status WITHOUT EVER collecting recovery keys.
    /// </summary>
    public OfflineScanPreflightReport CheckOfflineScanPreflight()
    {
        var reasons = new List<string>();
        var defender = ProbeDefenderReadOnly();
        if (!defender.Present || !defender.ServiceRunning)
        {
            reasons.Add("Microsoft Defender indisponível ou serviço WinDefend parado.");
        }

        bool winReEnabled = ProbeWinReEnabled();
        if (!winReEnabled)
        {
            reasons.Add("WinRE não confirmado como habilitado (reagentc /info).");
        }

        string bitLocker = ProbeBitLockerProtectionStatusOnly();
        bool bitLockerActive = bitLocker.Contains("Ativo", StringComparison.OrdinalIgnoreCase)
            || bitLocker.Contains("Desconhecido", StringComparison.OrdinalIgnoreCase);

        bool eligible = reasons.Count == 0;
        string summary = eligible
            ? "Pré-requisitos básicos atendidos. Exige confirmação R2 explícita e reinício imediato; salve o trabalho e tenha sua chave BitLocker acessível fora do IGNITE."
            : $"Microsoft Defender Offline bloqueado: {string.Join(" ", reasons)}";

        return new OfflineScanPreflightReport(
            eligible,
            defender.Present && defender.ServiceRunning,
            winReEnabled,
            bitLocker,
            bitLockerActive,
            reasons,
            summary);
    }

    private static bool ProbeWinReEnabled()
    {
        try
        {
            string reagentc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "reagentc.exe");
            if (!File.Exists(reagentc)) return false;

            var psi = new ProcessStartInfo(reagentc)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/info");
            using var p = Process.Start(psi);
            if (p is null) return false;

            // M-05 fix: drain stdout + stderr concurrently with bounded wait and kill on timeout (no deadlock/orphan)
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(3000))
            {
                try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return false;
            }
            string output = outTask.Wait(1000) ? outTask.Result : string.Empty;
            _ = errTask.Wait(500);
            return p.ExitCode == 0 &&
                   (output.Contains("Enabled", StringComparison.OrdinalIgnoreCase) ||
                    output.Contains("Habilitado", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Queries ONLY BitLocker ProtectionStatus enum (0=Off, 1=On, 2=Unknown) on the actual OS drive (M-05).
    /// NEVER invokes GetKeyProtectorNumericalPassword or accesses recovery keys (AC118).
    /// </summary>
    private static string ProbeBitLockerProtectionStatusOnly()
    {
        string osDrive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\').ToUpperInvariant();
        if (osDrive.Length != 2 || !char.IsAsciiLetter(osDrive[0]) || osDrive[1] != ':') osDrive = "C:";

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2\Security\MicrosoftVolumeEncryption",
                $"SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume WHERE DriveLetter = '{osDrive}'");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    uint status = obj["ProtectionStatus"] is not null ? Convert.ToUInt32(obj["ProtectionStatus"]) : 2u;
                    return status switch
                    {
                        0 => $"Desativado ({osDrive})",
                        1 => $"Ativo ({osDrive}) — mantenha sua chave de recuperação fora do IGNITE",
                        _ => $"Desconhecido ({osDrive}) — verifique sua chave antes de reiniciar"
                    };
                }
            }
            return "Não aplicável / sem volume criptografável reportado";
        }
        catch
        {
            return "Desconhecido (consulta exige elevação — nunca presumir desativado)";
        }
    }
}
