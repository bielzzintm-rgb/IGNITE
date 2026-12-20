using System.Net.NetworkInformation;
using System.ServiceProcess;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record PostInfectionSurfaceItem(
    string Area,
    string Source,
    string StatusLabel,
    int ObservedCount,
    bool AttentionFlagged,
    string Detail);

public sealed record PostInfectionRecoveryReport(
    DateTimeOffset CapturedUtc,
    bool SevereInfectionFlagged,
    bool PerformanceTuningSuspended,
    IReadOnlyList<PostInfectionSurfaceItem> Surfaces,
    IReadOnlyList<string> RecommendedNextSteps,
    string Summary);

/// <summary>
/// Read-only post-infection inventory &amp; recovery guidance engine (F30; AC145, AC146, AC148).
/// Inspects startup persistence, third-party services, WinINET proxy/DNS/hosts network hijack indicators,
/// and quarantine/security state WITHOUT claiming total cure or automatically deleting unknown persistence.
/// Blocks reckless performance tuning when active/severe infection is flagged.
/// </summary>
public sealed class PostInfectionRecoveryService
{
    private readonly StartupInventoryService _startup;
    private readonly SecurityCenterProbeService _security;
    private readonly RecoveryJournalStore _journal;
    private readonly string _hostsFilePath;

    public PostInfectionRecoveryService(
        StartupInventoryService startup,
        SecurityCenterProbeService security,
        RecoveryJournalStore journal,
        string? hostsFilePath = null)
    {
        _startup = startup ?? throw new ArgumentNullException(nameof(startup));
        _security = security ?? throw new ArgumentNullException(nameof(security));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _hostsFilePath = string.IsNullOrWhiteSpace(hostsFilePath)
            ? Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts")
            : hostsFilePath;
    }

    /// <summary>
    /// Runs a pure read-only inventory of post-infection persistence and hijack surfaces (AC145, AC146).
    /// </summary>
    public PostInfectionRecoveryReport InspectPostInfectionSurfaces(
        int unmitigatedDetectionsCount = 0,
        bool explicitSevereInfectionFlag = false)
    {
        var surfaces = new List<PostInfectionSurfaceItem>();

        // 1. Startup Run entries (reusing StartupInventoryService)
        var startupItems = _startup.GetStartupItems();
        int suspiciousStartup = startupItems.Count(s =>
            s.CommandPreview.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase) ||
            (s.CommandPreview.Contains(@"\AppData\Roaming\", StringComparison.OrdinalIgnoreCase) && s.CommandPreview.Contains("powershell", StringComparison.OrdinalIgnoreCase)));
        surfaces.Add(new PostInfectionSurfaceItem(
            "Inicialização e tarefas",
            "Windows Run (HKCU/HKLM/Pastas)",
            suspiciousStartup > 0 ? $"Atenção ({suspiciousStartup} item(ns) para revisar)" : $"Verificado ({startupItems.Count} item(ns))",
            startupItems.Count,
            suspiciousStartup > 0,
            suspiciousStartup > 0
                ? "Entradas em diretórios temporários/scripts detectadas. Persistência não prova malware — revise individualmente."
                : $"{startupItems.Count} entrada(s) de inicialização inventariada(s); nenhuma mutação executada."));

        // 2. Non-Windows / third-party running services
        var (svcTotal, thirdPartyRunning) = InspectThirdPartyServicesReadOnly();
        surfaces.Add(new PostInfectionSurfaceItem(
            "Serviços e processos",
            "Windows SCM (somente leitura)",
            $"Verificado ({thirdPartyRunning} ativo(s) não-sistema / {svcTotal} total)",
            thirdPartyRunning,
            false,
            "Serviços de terceiros listados somente para auditoria; serviços críticos do Windows nunca são alterados."));

        // 3. WinINET Proxy (+ AutoConfigURL PAC script hijack check, M-06), DNS & hosts file custom mappings
        var (proxyEnabled, proxyServer, pacUrl) = ReadWinInetProxyReadOnly();
        var dnsServers = ReadActiveDnsServersReadOnly();
        int customHostsEntries = CountCustomHostsEntries(_hostsFilePath);
        bool hasPac = !string.IsNullOrWhiteSpace(pacUrl);
        bool networkAttention = proxyEnabled || hasPac || customHostsEntries > 0;
        surfaces.Add(new PostInfectionSurfaceItem(
            "Proxy, DNS e hosts",
            "WinINET (Proxy/PAC) + NetworkInterface + hosts",
            networkAttention ? "Atenção (proxy/PAC/hosts personalizados)" : "Verificado (configuração padrão)",
            dnsServers.Count + customHostsEntries,
            networkAttention,
            $"Proxy: {(proxyEnabled ? $"Ativo ({proxyServer})" : "Desativado")}" +
            $"{(hasPac ? $" | PAC AutoConfigURL: {pacUrl}" : string.Empty)}" +
            $" | DNS ativos: {(dnsServers.Count > 0 ? string.Join(", ", dnsServers.Take(3)) : "N/D")} | Entradas customizadas em hosts: {customHostsEntries}."));

        // 4. Resident AV & System Integrity posture
        var secInv = _security.InspectSecurityProviders();
        bool avAttention = !secInv.ResidentAntivirusProducts.Any(a => a.IsEnabled) && secInv.Defender.RealTimeProtectionEnabled != true;
        surfaces.Add(new PostInfectionSurfaceItem(
            "Proteção e integridade",
            "WSC / Defender / SFC / DISM",
            avAttention ? "Atenção / Desconhecido" : "Verificado (residente reportado)",
            secInv.ResidentAntivirusProducts.Count,
            avAttention,
            secInv.OverallResidentSummary));

        // 5. IGNITE Quarantine Vault history
        var vaultItems = _journal.GetQuarantineRecords(200);
        int activeIsolated = vaultItems.Count(v => v.State is QuarantineTransactionState.IsolatedVerified or QuarantineTransactionState.Partial);
        int partialVault = vaultItems.Count(v => v.State == QuarantineTransactionState.Partial);
        surfaces.Add(new PostInfectionSurfaceItem(
            "Quarentena (Cofre IGNITE)",
            "SQLite quarantine_vault_records",
            partialVault > 0 ? $"Atenção ({partialVault} parcial)" : $"{activeIsolated} isolado(s) / {vaultItems.Count} registro(s)",
            vaultItems.Count,
            partialVault > 0,
            partialVault > 0
                ? "Há item(ns) com cópia no cofre cuja remoção do original falhou; finalize a triagem antes de prosseguir."
                : "Histórico do cofre local verificado (separado do histórico do Defender)."));

        bool severe = explicitSevereInfectionFlag || unmitigatedDetectionsCount > 0 || partialVault > 0;

        var nextSteps = new List<string>();
        if (severe)
        {
            nextSteps.Add("Suspenda alterações de desempenho/overclock até concluir a contenção da ameaça (AC146).");
            nextSteps.Add("Revise detecções confirmadas no Cofre IGNITE ou utilize mídia confiável de recuperação offline.");
            nextSteps.Add("Altere senhas sensíveis a partir de outro dispositivo confiável e limpo.");
            nextSteps.Add("Após conter ameaças ativas, avalie backup confiável e integridade via DISM RestoreHealth -> SFC /scannow.");
        }
        else
        {
            nextSteps.Add("Revise itens com sinalização de atenção acima (persistência ou proxy/hosts personalizados não provam infecção por si só).");
            nextSteps.Add("Mantenha base ClamAV atualizada (<= 48h) e backups externos regulares.");
            nextSteps.Add("Nenhuma ferramenta garante cura universal; em caso de comprometimento grave, prefira reinstalação limpa.");
        }

        string summary = severe
            ? "Atenção: sinais de infecção ativa ou contenção incompleta. Alterações de desempenho foram sinalizadas para suspensão; siga o plano seguro."
            : $"Inventário pós-infecção concluído ({surfaces.Count} superfícies lidas sem mutação).";

        return new PostInfectionRecoveryReport(
            DateTimeOffset.UtcNow,
            severe,
            PerformanceTuningSuspended: severe,
            surfaces,
            nextSteps,
            summary);
    }

    private static (int Total, int ThirdPartyRunning) InspectThirdPartyServicesReadOnly()
    {
        try
        {
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            var services = ServiceController.GetServices();
            int total = services.Length;
            int thirdPartyRunning = 0;
            foreach (var svc in services)
            {
                using (svc)
                {
                    if (svc.Status != ServiceControllerStatus.Running) continue;
                    try
                    {
                        using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{svc.ServiceName}");
                        string rawImg = key?.GetValue("ImagePath")?.ToString()?.Trim() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(rawImg)) continue;

                        // M-06 fix: expand environment vars & verify exact Windows root prefix (no spoofed C:\Temp\Windows\svchost.exe!)
                        string expanded = Environment.ExpandEnvironmentVariables(rawImg).Trim().Trim('"');
                        if (expanded.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
                        {
                            expanded = winDir + expanded[@"\SystemRoot\".Length..];
                        }
                        if (!expanded.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
                        {
                            thirdPartyRunning++;
                        }
                    }
                    catch { /* skip inaccessible service key */ }
                }
            }
            return (total, thirdPartyRunning);
        }
        catch
        {
            return (0, 0);
        }
    }

    private static (bool Enabled, string Server, string AutoConfigUrl) ReadWinInetProxyReadOnly()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key is null) return (false, string.Empty, string.Empty);
            int enabled = key.GetValue("ProxyEnable") is int v ? v : 0;
            string server = key.GetValue("ProxyServer")?.ToString() ?? string.Empty;
            string pac = key.GetValue("AutoConfigURL")?.ToString()?.Trim() ?? string.Empty;
            return (enabled != 0, server, pac);
        }
        catch
        {
            return (false, string.Empty, string.Empty);
        }
    }

    private static List<string> ReadActiveDnsServersReadOnly()
    {
        var servers = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var addr in ni.GetIPProperties().DnsAddresses)
                {
                    string s = addr.ToString();
                    if (!servers.Contains(s, StringComparer.OrdinalIgnoreCase)) servers.Add(s);
                }
            }
        }
        catch { /* ignore */ }
        return servers;
    }

    /// <summary>
    /// Counts custom non-loopback entries in hosts after stripping inline # comments (M-06).
    /// Defeats bypasses like "1.2.3.4 bank.com # localhost".
    /// </summary>
    public static int CountCustomHostsEntries(string hostsPath)
    {
        try
        {
            if (!File.Exists(hostsPath)) return 0;
            int count = 0;
            foreach (string rawLine in File.ReadLines(hostsPath))
            {
                int hashIdx = rawLine.IndexOf('#');
                string line = (hashIdx >= 0 ? rawLine[..hashIdx] : rawLine).Trim();
                if (line.Length == 0) continue;
                string[] tokens = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2) continue;

                bool isLoopbackIp = tokens[0] is "127.0.0.1" or "::1";
                bool allLocalhost = tokens.Skip(1).All(h => h.Equals("localhost", StringComparison.OrdinalIgnoreCase));
                if (isLoopbackIp && allLocalhost) continue;

                count++;
            }
            return count;
        }
        catch
        {
            return 0;
        }
    }
}
