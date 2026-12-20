using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record NetworkAdapterInfo(
    Guid AdapterGuid,
    string Name,
    string Description,
    string InterfaceType,
    OperationalStatus Status,
    long LinkSpeedMbps,
    bool IsVpnOrTunnel,
    bool IsVirtualAdapter,
    bool IsPolicyManaged,
    bool Ipv4DnsIsDhcp,
    bool Ipv6DnsIsDhcp,
    IReadOnlyList<string> EffectiveIpv4Dns,
    IReadOnlyList<string> EffectiveIpv6Dns,
    string? DefaultGatewayIpv4,
    bool IsMutationEligible,
    string EligibilityReason,
    bool Ipv4ModeKnown = true,
    bool Ipv6ModeKnown = true,
    string? DefaultGatewayIpv6 = null,
    string ConfiguredIpv4DnsNormalized = "",
    string ConfiguredIpv6DnsNormalized = "")
{
    public string EffectiveIpv4Display => EffectiveIpv4Dns.Count == 0 ? "N/D" : string.Join(", ", EffectiveIpv4Dns);
    public string EffectiveIpv6Display => EffectiveIpv6Dns.Count == 0 ? "N/D" : string.Join(", ", EffectiveIpv6Dns);
    public string ModeSummary => $"IPv4: {(Ipv4ModeKnown ? (Ipv4DnsIsDhcp ? "Automático (DHCP)" : "Manual") : "N/D")} • IPv6: {(Ipv6ModeKnown ? (Ipv6DnsIsDhcp ? "Automático" : "Manual") : "N/D")}";

    public bool IsEligibleForFamily(bool ipv6)
    {
        if (!IsMutationEligible) return false;
        return ipv6
            ? Ipv6ModeKnown && !string.IsNullOrWhiteSpace(DefaultGatewayIpv6)
            : Ipv4ModeKnown && !string.IsNullOrWhiteSpace(DefaultGatewayIpv4);
    }

    public override string ToString() => $"{Name} ({Status})";
}

public sealed record DnsPresetDefinition(
    string Id,
    string Provider,
    string PurposeLabel,
    IReadOnlyList<string> Ipv4Servers,
    IReadOnlyList<string> Ipv6Servers,
    string PrivacyNote);

public sealed record DnsBenchmarkRow(
    string PresetId,
    string DisplayName,
    string Family,
    string ServersDisplay,
    double? MedianMs,
    double? P95Ms,
    double ResponseRatePercent,
    int SamplesSent,
    int SamplesAnswered,
    string StatusLabel,
    bool IsEligibleForRecommendation)
{
    public string MedianDisplay => MedianMs.HasValue ? $"{MedianMs.Value:F1} ms" : "N/D";
    public string P95Display => P95Ms.HasValue ? $"{P95Ms.Value:F1} ms" : "N/D";
    public string ResponsesDisplay => $"{SamplesAnswered}/{SamplesSent} ({ResponseRatePercent:F0}%)";
    public string NormalizedServersCsv => string.Join(",", ServersDisplay.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

public sealed record NetworkDiagnosticsSnapshot(
    string AdapterName,
    string GatewayAddress,
    double? GatewayPingMedianMs,
    double? GatewayJitterMs,
    double? GatewayLossPercent,
    double? CurrentDnsMedianMs,
    long LinkSpeedMbps,
    bool Ipv6RoutePresent,
    string PolicyStatus,
    string LimitationsNote,
    DateTimeOffset CapturedUtc);

public sealed record DnsMutationResult(
    bool Succeeded,
    ActionLifecycleState LifecycleState,
    string Summary,
    string? ChangeId = null);

/// <summary>
/// IGNITE 5.1.1 / 5.5 Native Network &amp; IGNITE DNS Engine (F31, AC153-AC164, hardened for P0-5, P1-9, P2-4).
/// - Tracks per-family ModeKnown + configured NameServer CSV from GetInterfaceDnsSettings for exact CAS readback.
/// - Direct interleaved RFC 1035 UDP DNS benchmark requiring OPCODE=0, TC=0, RCODE=0 (NOERROR), ANCOUNT>=1, crypto TXID.
/// - Inspects BOTH Policies &amp; Dnscache\Parameters\DnsPolicyConfig NRPT + AD domain join + modern VPN adapters.
/// </summary>
public sealed class NetworkDnsService
{
    private const uint DnsInterfaceSettingsVersion1 = 1;
    private const ulong DnsSettingIpv6 = 0x0001;
    private const ulong DnsSettingNameServer = 0x0002;

    private static readonly string[] NeutralBenchmarkDomains =
    [
        "example.com",
        "iana.org",
        "cloudflare.com",
        "microsoft.com"
    ];

    public static readonly IReadOnlyList<DnsPresetDefinition> BuiltInPresets =
    [
        new("cloudflare_standard", "Cloudflare", "Padrão (rápido / sem filtro)",
            ["1.1.1.1", "1.0.0.1"], ["2606:4700:4700::1111", "2606:4700:4700::1001"],
            "Cada resolver consultado recebe as queries DNS e seu IP de origem."),
        new("google_public", "Google", "Padrão (DNS público)",
            ["8.8.8.8", "8.8.4.4"], ["2001:4860:4860::8888", "2001:4860:4860::8844"],
            "Cada resolver consultado recebe as queries DNS e seu IP de origem."),
        new("quad9_secure", "Quad9", "Filtro de ameaças",
            ["9.9.9.9", "149.112.112.112"], ["2620:fe::fe", "2620:fe::9"],
            "Bloqueio de domínios maliciosos conhecido; não misturar com perfis sem filtro.")
    ];

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DNS_INTERFACE_SETTINGS
    {
        public uint Version;
        public ulong Flags;
        public nint Domain;
        public nint NameServer;
        public nint SearchList;
        public uint RegistrationEnabled;
        public uint RegisterAdapterName;
        public uint EnableLLMNR;
        public uint QueryAdapterName;
        public nint ProfileNameServer;
    }

    [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
    private static extern int GetInterfaceDnsSettings(Guid interfaceGuid, ref DNS_INTERFACE_SETTINGS settings);

    [DllImport("iphlpapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SetInterfaceDnsSettings(Guid interfaceGuid, ref DNS_INTERFACE_SETTINGS settings);

    [DllImport("iphlpapi.dll")]
    private static extern void FreeInterfaceDnsSettings(ref DNS_INTERFACE_SETTINGS settings);

    [DllImport("dnsapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DnsFlushResolverCache();

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetGetJoinInformation(string? server, out nint nameBuffer, out int bufferType);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(nint buffer);

    private readonly RecoveryJournalStore _journal;

    public NetworkDnsService(RecoveryJournalStore journal)
    {
        _journal = journal;
    }

    public bool IsNativeDnsApiSupported => Environment.OSVersion.Version.Build >= 19041;

    public IReadOnlyList<NetworkAdapterInfo> InspectAdapters(bool gameOrLiveActive = false)
    {
        bool nrptOrDomainPolicy = HasNrptOrCorporateDnsPolicy();
        var list = new List<NetworkAdapterInfo>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                continue;

            if (!Guid.TryParse(nic.Id, out Guid adapterGuid))
                continue;

            string desc = nic.Description ?? "";
            string name = nic.Name ?? "";
            string combined = $"{name} {desc}";

            // P1-9 fix: expanded VPN/virtual detection on both Name & Description + IF_TYPE_PROP_VIRTUAL (53)
            bool isVpn = nic.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp
                || (int)nic.NetworkInterfaceType == 53
                || ContainsAny(combined, "VPN", "WireGuard", "Wintun", "WARP", "TAP-Windows", "ZeroTier", "Tailscale", "OpenVPN", "AnyConnect", "GlobalProtect", "PANGP", "Fortinet", "NordLynx", "Mullvad", "ProtonVPN");

            bool isVirtual = ContainsAny(combined, "Hyper-V", "VMware", "VirtualBox", "vEthernet", "Loopback", "WSL", "Docker", "Radmin");

            var props = nic.GetIPProperties();
            var effV4 = props.DnsAddresses
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString()).Distinct().ToList();
            var effV6 = props.DnsAddresses
                .Where(a => a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6SiteLocal)
                .Select(a => a.ToString()).Distinct().ToList();

            string? gw4 = props.GatewayAddresses
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
            string? gw6 = props.GatewayAddresses
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6)?.Address.ToString();

            // P0-5 fix: read exact configured NameServer + ModeKnown per family independently
            bool v4Dhcp = ReadDnsModeAndServers(adapterGuid, ipv6: false, out bool v4Known, out string cfgV4);
            bool v6Dhcp = ReadDnsModeAndServers(adapterGuid, ipv6: true, out bool v6Known, out string cfgV6);

            bool policyOk = !isVpn && !isVirtual && !nrptOrDomainPolicy && nic.OperationalStatus == OperationalStatus.Up;
            bool anyFamilyEligible = (v4Known && !string.IsNullOrWhiteSpace(gw4)) || (v6Known && !string.IsNullOrWhiteSpace(gw6));

            bool eligible = Ignite55Contracts.EvaluateDnsGate(new DnsGateInput(
                Identity: adapterGuid != Guid.Empty,
                ModeKnown: anyFamilyEligible,
                PolicyAllowed: policyOk,
                ExplicitConsent: true,
                RouteVerified: anyFamilyEligible,
                Restorable: anyFamilyEligible,
                ConflictActive: gameOrLiveActive,
                FamilyValid: true,
                ManualRequest: true));

            string reason = eligible
                ? "Elegível para benchmark e alteração R2 sob confirmação individual."
                : isVpn ? "Bloqueado: adaptador VPN/túnel detectado (não contornar política VPN)."
                : isVirtual ? "Bloqueado: interface virtual/Hyper-V/VM não elegível."
                : nrptOrDomainPolicy ? "Bloqueado: política corporativa/domínio AD/NRPT/MDM detectada."
                : nic.OperationalStatus != OperationalStatus.Up ? $"Inativo ({nic.OperationalStatus})."
                : gameOrLiveActive ? "Bloqueado temporariamente: jogo ou transmissão ativa."
                : !anyFamilyEligible ? "Sem gateway verificado ou modo DNS original desconhecido — mutação bloqueada."
                : "Mutação bloqueada pelas políticas de rede.";

            list.Add(new NetworkAdapterInfo(
                adapterGuid,
                name,
                desc,
                nic.NetworkInterfaceType.ToString(),
                nic.OperationalStatus,
                nic.Speed > 0 ? nic.Speed / 1_000_000 : 0,
                isVpn,
                isVirtual,
                nrptOrDomainPolicy,
                v4Dhcp,
                v6Dhcp,
                effV4,
                effV6,
                gw4,
                eligible,
                reason,
                v4Known,
                v6Known,
                gw6,
                cfgV4,
                cfgV6));
        }

        return list.OrderByDescending(a => a.Status == OperationalStatus.Up)
            .ThenByDescending(a => a.IsMutationEligible)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Runs INTERLEAVED direct RFC 1035 UDP DNS benchmark (1 warm-up + 12 interleaved rounds across all servers, NEVER ICMP) (AC155-AC157, P1-9).
    /// </summary>
    public async Task<IReadOnlyList<DnsBenchmarkRow>> RunDnsBenchmarkAsync(
        NetworkAdapterInfo adapter,
        string family,
        string? customIpPrimary = null,
        string? customIpSecondary = null,
        IProgress<(int Completed, int Total, string Detail)>? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        bool isV6 = string.Equals(family, "IPv6", StringComparison.OrdinalIgnoreCase);

        var targets = new List<(string Id, string Label, IReadOnlyList<string> Servers)>();
        foreach (var preset in BuiltInPresets)
        {
            var servers = isV6 ? preset.Ipv6Servers : preset.Ipv4Servers;
            targets.Add((preset.Id, $"{preset.Provider} • {preset.PurposeLabel}", servers));
        }

        var ispServers = isV6 ? adapter.EffectiveIpv6Dns : adapter.EffectiveIpv4Dns;
        if (ispServers.Count > 0)
        {
            targets.Add(("isp_current", "ISP / Atual (baseline)", ispServers.Take(2).ToArray()));
        }

        // P1-9 fix: surface invalid custom DNS IP as an explicit blocked row instead of silently dropping it
        var customErrorRows = new List<DnsBenchmarkRow>();
        if (!string.IsNullOrWhiteSpace(customIpPrimary))
        {
            if (Ignite55Contracts.IsValidCustomDnsIp(customIpPrimary, out var parsedP, out string errP)
                && ((isV6 && parsedP!.AddressFamily == AddressFamily.InterNetworkV6)
                    || (!isV6 && parsedP!.AddressFamily == AddressFamily.InterNetwork)))
            {
                var customList = new List<string> { parsedP.ToString() };
                if (!string.IsNullOrWhiteSpace(customIpSecondary))
                {
                    if (Ignite55Contracts.IsValidCustomDnsIp(customIpSecondary, out var parsedS, out string errS)
                        && parsedS!.AddressFamily == parsedP.AddressFamily)
                    {
                        customList.Add(parsedS.ToString());
                    }
                    else
                    {
                        customErrorRows.Add(new DnsBenchmarkRow("custom_invalid", "Personalizado (IP secundário inválido)", isV6 ? "IPv6" : "IPv4",
                            $"{customIpPrimary}, {customIpSecondary}", null, null, 0, 0, 0, $"Rejeitado: {errS}", false));
                    }
                }
                if (customErrorRows.Count == 0)
                    targets.Add(("custom", "Personalizado (validado)", customList));
            }
            else
            {
                string msg = string.IsNullOrEmpty(errP) ? $"IP incompatível com família {(isV6 ? "IPv6" : "IPv4")}." : errP;
                customErrorRows.Add(new DnsBenchmarkRow("custom_invalid", "Personalizado (IP inválido)", isV6 ? "IPv6" : "IPv4",
                    customIpPrimary.Trim(), null, null, 0, 0, 0, $"Rejeitado: {msg}", false));
            }
        }

        const int queriesPerAddress = Ignite55Contracts.MinimumDnsSamples; // 12
        var serverBuffers = new Dictionary<(string TargetId, int ServerIdx), List<double?>>();
        int totalOps = 0;
        foreach (var t in targets)
        {
            for (int si = 0; si < t.Servers.Count; si++)
            {
                serverBuffers[(t.Id, si)] = new List<double?>(queriesPerAddress);
                totalOps += queriesPerAddress + 1; // 1 warm-up + 12 measured
            }
        }

        int done = 0;
        // Round 0: Warm-up across all candidate servers
        foreach (var t in targets)
        {
            for (int si = 0; si < t.Servers.Count; si++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((done, totalOps, $"Warm-up DNS {t.Label} ({t.Servers[si]})…"));
                _ = await QueryDirectDnsUdpAsync(t.Servers[si], NeutralBenchmarkDomains[0], isV6, ct).ConfigureAwait(false);
                done++;
            }
        }

        // Rounds 1..12: Strictly INTERLEAVED across all providers (P1-9 fix!)
        for (int q = 0; q < queriesPerAddress; q++)
        {
            string domain = NeutralBenchmarkDomains[q % NeutralBenchmarkDomains.Length];
            foreach (var t in targets)
            {
                for (int si = 0; si < t.Servers.Count; si++)
                {
                    ct.ThrowIfCancellationRequested();
                    string serverIp = t.Servers[si];
                    progress?.Report((done, totalOps, $"Rodada {q + 1}/{queriesPerAddress} • {t.Label} ({serverIp})"));
                    double? rtt = await QueryDirectDnsUdpAsync(serverIp, domain, isV6, ct).ConfigureAwait(false);
                    serverBuffers[(t.Id, si)].Add(rtt);
                    done++;
                }
            }
        }

        bool adapterEligibleForFamily = adapter.IsEligibleForFamily(isV6);
        var results = new List<DnsBenchmarkRow>(customErrorRows);
        foreach (var t in targets)
        {
            var allSamples = new List<double?>();
            var perServerSummaries = new List<DnsMeasurementSummary?>();
            for (int si = 0; si < t.Servers.Count; si++)
            {
                var samples = serverBuffers[(t.Id, si)];
                allSamples.AddRange(samples);
                perServerSummaries.Add(Ignite55Contracts.MeasureDnsSamples(samples));
            }

            int answered = allSamples.Count(x => x.HasValue);
            double ratePct = allSamples.Count > 0 ? (double)answered / allSamples.Count * 100.0 : 0.0;
            bool allAddressesPassed = perServerSummaries.Count > 0 && perServerSummaries.All(s => s is not null);

            double? median = allAddressesPassed ? Math.Round(perServerSummaries.Max(s => s!.MedianMs), 1) : null;
            double? p95 = allAddressesPassed ? Math.Round(perServerSummaries.Max(s => s!.P95Ms), 1) : null;

            string status = !adapterEligibleForFamily
                ? $"Medido (mutação {(isV6 ? "IPv6" : "IPv4")} bloqueada por política/VPN/rota)"
                : allAddressesPassed
                    ? "Elegível (>= 95% respostas NOERROR)"
                    : answered == 0
                        ? "Sem resposta / timeout (rota ou família indisponível)"
                        : $"Insuficiente ({ratePct:F0}% < 95%)";

            results.Add(new DnsBenchmarkRow(
                t.Id,
                t.Label,
                isV6 ? "IPv6" : "IPv4",
                string.Join(",", t.Servers), // P0-5 fix: canonical comma-separated without whitespace!
                median,
                p95,
                Math.Round(ratePct, 1),
                allSamples.Count,
                answered,
                status,
                allAddressesPassed && adapterEligibleForFamily));
        }

        return results.OrderByDescending(r => r.IsEligibleForRecommendation)
            .ThenBy(r => r.P95Ms ?? double.MaxValue)
            .ToArray();
    }

    public async Task<NetworkDiagnosticsSnapshot> RunNetworkDiagnosticsAsync(NetworkAdapterInfo adapter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(adapter);

        string gw = adapter.DefaultGatewayIpv4 ?? "N/D";
        double? pingMedian = null;
        double? jitter = null;
        double? lossPct = null;

        if (!string.IsNullOrWhiteSpace(adapter.DefaultGatewayIpv4))
        {
            const int pings = 8;
            var rtts = new List<double>();
            using var pinger = new Ping();
            for (int i = 0; i < pings; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var reply = await pinger.SendPingAsync(adapter.DefaultGatewayIpv4, 1000).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success)
                        rtts.Add(reply.RoundtripTime);
                }
                catch { /* ICMP blocked -> N/D */ }
            }

            lossPct = Math.Round((pings - rtts.Count) * 100.0 / pings, 1);
            if (rtts.Count > 0)
            {
                pingMedian = ComputeMedian(rtts);
                if (rtts.Count >= 2)
                {
                    double sumDelta = 0;
                    for (int i = 1; i < rtts.Count; i++)
                        sumDelta += Math.Abs(rtts[i] - rtts[i - 1]);
                    jitter = Math.Round(sumDelta / (rtts.Count - 1), 2);
                }
            }
        }

        double? dnsMedian = null;
        string? primaryDns = adapter.EffectiveIpv4Dns.Count > 0 ? adapter.EffectiveIpv4Dns[0] : null;
        if (!string.IsNullOrWhiteSpace(primaryDns))
        {
            var dnsRtts = new List<double>();
            for (int i = 0; i < 4; i++)
            {
                ct.ThrowIfCancellationRequested();
                double? rtt = await QueryDirectDnsUdpAsync(primaryDns, NeutralBenchmarkDomains[i % NeutralBenchmarkDomains.Length], ipv6Record: false, ct).ConfigureAwait(false);
                if (rtt.HasValue) dnsRtts.Add(rtt.Value);
            }
            if (dnsRtts.Count > 0)
            {
                // P2-4 fix: proper even-count median averaging middle two samples
                dnsMedian = Math.Round(ComputeMedian(dnsRtts), 1);
            }
        }

        return new NetworkDiagnosticsSnapshot(
            adapter.Name,
            gw,
            pingMedian,
            jitter,
            lossPct,
            dnsMedian,
            adapter.LinkSpeedMbps,
            adapter.EffectiveIpv6Dns.Count > 0 || !string.IsNullOrWhiteSpace(adapter.DefaultGatewayIpv6),
            adapter.EligibilityReason,
            "Ping ICMP ao gateway, jitter (média de |ΔRTT| consecutivo) e consulta DNS são métricas distintas. Ping in-game depende exclusivamente do servidor do jogo.",
            DateTimeOffset.UtcNow);
    }

    public static bool ApplyInterfaceDnsNative(Guid adapterGuid, bool ipv6, string? commaSeparatedServers, out string error)
    {
        error = "";
        if (Environment.OSVersion.Version.Build < 19041)
        {
            error = "API nativa SetInterfaceDnsSettings requer Windows 10 build 19041 ou superior.";
            return false;
        }

        var settings = new DNS_INTERFACE_SETTINGS
        {
            Version = DnsInterfaceSettingsVersion1,
            Flags = DnsSettingNameServer | (ipv6 ? DnsSettingIpv6 : 0UL),
            NameServer = Marshal.StringToHGlobalUni(commaSeparatedServers ?? "")
        };

        try
        {
            int rc = SetInterfaceDnsSettings(adapterGuid, ref settings);
            if (rc != 0)
            {
                error = $"SetInterfaceDnsSettings falhou com código Win32 {rc}.";
                return false;
            }
            return true;
        }
        finally
        {
            if (settings.NameServer != nint.Zero)
                Marshal.FreeHGlobal(settings.NameServer);
        }
    }

    public static bool FlushDnsCacheIsolated()
    {
        try { return DnsFlushResolverCache(); }
        catch { return false; }
    }

    public IReadOnlyList<DnsChangeRecord> GetHistory(int limit = 50) => _journal.GetDnsChangeHistory(limit);

    public static string NormalizeServersCsv(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var normalized = raw.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => IPAddress.TryParse(s, out var ip) ? ip.ToString() : s)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return string.Join(",", normalized);
    }

    private bool ReadDnsModeAndServers(Guid adapterGuid, bool ipv6, out bool modeKnown, out string normalizedConfiguredCsv)
    {
        modeKnown = false;
        normalizedConfiguredCsv = "";
        if (IsNativeDnsApiSupported)
        {
            var settings = new DNS_INTERFACE_SETTINGS
            {
                Version = DnsInterfaceSettingsVersion1,
                Flags = ipv6 ? DnsSettingIpv6 : 0UL
            };
            try
            {
                int rc = GetInterfaceDnsSettings(adapterGuid, ref settings);
                if (rc == 0)
                {
                    try
                    {
                        string? ns = settings.NameServer != nint.Zero ? Marshal.PtrToStringUni(settings.NameServer) : null;
                        normalizedConfiguredCsv = NormalizeServersCsv(ns);
                        modeKnown = true;
                        return string.IsNullOrWhiteSpace(normalizedConfiguredCsv);
                    }
                    finally
                    {
                        FreeInterfaceDnsSettings(ref settings);
                    }
                }
            }
            catch { /* fallback to registry */ }
        }

        try
        {
            string subPath = ipv6
                ? $@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\{adapterGuid:B}"
                : $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{adapterGuid:B}";
            using var key = Registry.LocalMachine.OpenSubKey(subPath);
            if (key is not null)
            {
                string? ns = key.GetValue("NameServer")?.ToString();
                normalizedConfiguredCsv = NormalizeServersCsv(ns);
                modeKnown = true;
                return string.IsNullOrWhiteSpace(normalizedConfiguredCsv);
            }
        }
        catch { /* unknown */ }

        return false; // P0-5 fix: unknown mode never fabricates DHCP=true
    }

    private static bool HasNrptOrCorporateDnsPolicy()
    {
        try
        {
            using var nrptPol = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient\DnsPolicyConfig");
            if (nrptPol is not null && nrptPol.SubKeyCount > 0) return true;

            // P1-9 fix: also check local/MDM/AlwaysOnVPN NRPT rules!
            using var nrptSvc = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig");
            if (nrptSvc is not null && nrptSvc.SubKeyCount > 0) return true;

            using var pol = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient");
            if (pol is not null && pol.GetValue("EnableDoh") is not null) return true;

            // Check AD domain join (NetSetupDomainName = 3)
            if (NetGetJoinInformation(null, out nint buf, out int joinStatus) == 0)
            {
                if (buf != nint.Zero) _ = NetApiBufferFree(buf);
                if (joinStatus == 3) return true;
            }
        }
        catch { return true; } // Fail closed on policy probe error
        return false;
    }

    /// <summary>
    /// P1-9 hardened RFC 1035 DNS A/AAAA wire query: requires OPCODE=0, TC=0, RCODE=0 (NOERROR), ANCOUNT>=1, crypto TXID, RFC bounds, and honors cancellation.
    /// </summary>
    private static async Task<double?> QueryDirectDnsUdpAsync(string serverIp, string domain, bool ipv6Record, CancellationToken ct)
    {
        if (!IPAddress.TryParse(serverIp, out var ip))
            return null;

        byte[] query = BuildDnsQueryPacket(domain, ipv6Record ? (ushort)28 : (ushort)1, out ushort txId);
        using var udp = new UdpClient(ip.AddressFamily);
        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(1200);

        try
        {
            udp.Connect(ip, 53);
            await udp.SendAsync(query, timeoutCts.Token).ConfigureAwait(false);
            var resp = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            if (resp.Buffer.Length < 12) return null;
            ushort respId = (ushort)((resp.Buffer[0] << 8) | resp.Buffer[1]);
            if (respId != txId) return null;

            bool isResponse = (resp.Buffer[2] & 0x80) != 0;
            int opcode = (resp.Buffer[2] >> 3) & 0x0F;
            bool truncated = (resp.Buffer[2] & 0x02) != 0;
            int rcode = resp.Buffer[3] & 0x0F;
            ushort anCount = (ushort)((resp.Buffer[6] << 8) | resp.Buffer[7]);

            // P1-9 fix: reject NXDOMAIN, truncated, non-standard opcode, and empty answers!
            if (!isResponse || opcode != 0 || truncated || rcode != 0 || anCount == 0)
                return null;

            return Math.Round(sw.Elapsed.TotalMilliseconds, 2);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // Never swallow caller cancellation!
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildDnsQueryPacket(string domain, ushort qtype, out ushort txId)
    {
        txId = (ushort)RandomNumberGenerator.GetInt32(1, 65536);
        using var ms = new MemoryStream(64);
        ms.WriteByte((byte)(txId >> 8));
        ms.WriteByte((byte)(txId & 0xFF));
        ms.WriteByte(0x01); // RD = 1
        ms.WriteByte(0x00);
        ms.WriteByte(0x00); ms.WriteByte(0x01); // QDCOUNT = 1
        ms.WriteByte(0x00); ms.WriteByte(0x00);
        ms.WriteByte(0x00); ms.WriteByte(0x00);
        ms.WriteByte(0x00); ms.WriteByte(0x00);

        int totalLen = 1;
        foreach (string label in domain.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            byte[] bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length == 0 || bytes.Length > 63 || totalLen + bytes.Length + 1 > 255)
                throw new ArgumentException("Domínio DNS fora dos limites RFC 1035.", nameof(domain));
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes, 0, bytes.Length);
            totalLen += bytes.Length + 1;
        }
        ms.WriteByte(0x00);
        ms.WriteByte((byte)(qtype >> 8));
        ms.WriteByte((byte)(qtype & 0xFF));
        ms.WriteByte(0x00); ms.WriteByte(0x01); // IN class
        return ms.ToArray();
    }

    private static double ComputeMedian(List<double> values)
    {
        var sorted = values.OrderBy(x => x).ToList();
        return sorted.Count % 2 == 1
            ? sorted[sorted.Count / 2]
            : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2.0;
    }

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));
}
