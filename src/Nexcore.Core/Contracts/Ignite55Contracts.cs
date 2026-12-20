using System.Text.RegularExpressions;

namespace Nexcore.Core.Contracts;

// =========================================================================
// IGNITE 5.1.1 (Rede/DNS + Jogos) & 5.5 (CPU Boost, Drivers, Métricas, UI)
// 1:1 verified port of reference/contracts_rede_jogos.py & reference/contracts55.py
// =========================================================================

public sealed record DnsMeasurementSummary(
    double ResponseRate,
    double MedianMs,
    double P95Ms,
    int SampleCount,
    int ValidCount);

public sealed record DnsPairComparison(
    double WorstP95Ms,
    double WorstMedianMs);

public sealed record DnsGateInput(
    bool Identity = true,
    bool ModeKnown = true,
    bool PolicyAllowed = true,
    bool ExplicitConsent = true,
    bool RouteVerified = true,
    bool Restorable = true,
    bool ConflictActive = false,
    bool FamilyValid = true,
    bool ManualRequest = true);

public sealed record DnsRestoreInput(
    bool SameAdapterIdentity,
    bool ExpectedCurrentMatches,
    bool OriginalModeKnown);

public sealed record GameProfileGateInput(
    bool Identity = true,
    bool SameSid = true,
    bool Compatible = true,
    bool Consent = true,
    bool Protected = false,
    string TargetPriority = "AboveNormal",
    bool BaselineReady = true,
    bool ExternalChangeDetected = false);

public sealed record CpuTimeSample(ulong Idle, ulong Kernel, ulong User);

public sealed record PowerProfileValues(
    int MinAcPercent,
    int MaxAcPercent,
    int EppAc,
    int ParkMinAcPercent,
    int MinDcPercent,
    int MaxDcPercent,
    int BoostModeAc,
    int FreqMaxCapMhzAc = 0);

public sealed record DriverFeedGateInput(
    bool Configured,
    bool SignatureValid,
    bool NotExpired,
    long Sequence,
    long LastSequence,
    bool Revoked = false);

public sealed record DriverInstallGateInput(
    string Source,
    bool WuaUsable = false,
    bool Identity = true,
    bool TrustValid = true,
    bool HashOk = true,
    bool RankValid = true,
    bool PolicyAllowed = true,
    bool BackupVerified = true,
    bool Consent = true,
    bool Homologated = true,
    bool CriticalDevice = false,
    bool GameOrLiveActive = false,
    bool TargetsEqual = true,
    bool FeedValid = false,
    bool ImportVerified = false,
    string? DownloadUrl = null,
    IReadOnlyList<string>? AllowedHosts = null);

public enum DriverInstallVerificationState
{
    NotVerified,
    Verified,
    RestartRequired
}

public enum OperationStage
{
    Idle,
    Analyzing,
    AwaitingConfirmation,
    AwaitingUac,
    Preparing,
    Executing,
    Cancelling,
    Verifying,
    Completed,
    Partial,
    Failed,
    Blocked,
    Cancelled,
    RebootRequired
}

public sealed record OperationProgressSnapshot(
    string OperationId,
    string ActionId,
    string Title,
    OperationStage Stage,
    string StageLabel,
    string CurrentActivity,
    double? PercentComplete,
    int ProcessedItems,
    int? TotalItems,
    int VerifiedItems,
    int RetryCount,
    bool CanCancelSafely,
    string? CancelDisabledReason,
    TimeSpan Elapsed,
    DateTimeOffset TimestampUtc,
    string? Summary,
    string? TechnicalDetails,
    string? FailedItem = null,
    string? NextActionHint = null);

public static class Ignite55Contracts
{
    public const int FastMetricTtlMs = 3000;
    public const int AgeP95TargetMs = 1500;
    public const int RenderP95TargetMs = 250;
    public const int MinimumDnsSamples = 12;
    public const double MinimumDnsResponseRate = 0.95;

    private static readonly HashSet<string> RetiredActionIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "tuning.official.handoff",
        "drivers.open.official"
    };

    public static bool IsRetiredAction(string? actionId) =>
        !string.IsNullOrWhiteSpace(actionId) && RetiredActionIds.Contains(actionId.Trim());

    // ---------------------------------------------------------------------
    // 5.1.1 Rede / DNS Contracts (reference/contracts_rede_jogos.py)
    // ---------------------------------------------------------------------

    public static DnsMeasurementSummary? MeasureDnsSamples(IReadOnlyList<double?> values)
    {
        if (values is null || values.Count < MinimumDnsSamples)
            return null;

        var valid = new List<double>(values.Count);
        foreach (double? v in values)
        {
            if (v.HasValue)
            {
                if (!double.IsFinite(v.Value) || v.Value < 0)
                    return null;
                valid.Add(v.Value);
            }
        }

        double rate = (double)valid.Count / values.Count;
        if (rate < MinimumDnsResponseRate || valid.Count == 0)
            return null;

        valid.Sort();
        double median = valid.Count % 2 == 1
            ? valid[valid.Count / 2]
            : (valid[(valid.Count / 2) - 1] + valid[valid.Count / 2]) / 2.0;

        int p95Idx = System.Math.Clamp((int)System.Math.Ceiling(0.95 * valid.Count) - 1, 0, valid.Count - 1);
        double p95 = valid[p95Idx];

        return new DnsMeasurementSummary(
            System.Math.Round(rate, 4),
            System.Math.Round(median, 2),
            System.Math.Round(p95, 2),
            values.Count,
            valid.Count);
    }

    public static DnsPairComparison? EvaluateDnsPair(
        IReadOnlyList<double?> primaryValues,
        IReadOnlyList<double?> secondaryValues,
        bool sameProfile = true,
        bool sameFamily = true,
        bool sameTransport = true,
        bool routeVerified = true)
    {
        if (!sameProfile || !sameFamily || !sameTransport || !routeVerified)
            return null;

        var a = MeasureDnsSamples(primaryValues);
        var b = MeasureDnsSamples(secondaryValues);
        if (a is null || b is null)
            return null;

        return new DnsPairComparison(
            System.Math.Max(a.P95Ms, b.P95Ms),
            System.Math.Max(a.MedianMs, b.MedianMs));
    }

    public static bool EvaluateDnsGate(DnsGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Identity
            && input.ModeKnown
            && input.PolicyAllowed
            && input.ExplicitConsent
            && input.RouteVerified
            && input.Restorable
            && input.FamilyValid
            && input.ManualRequest
            && !input.ConflictActive;
    }

    public static string EvaluateDnsRestore(DnsRestoreInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.SameAdapterIdentity && input.ExpectedCurrentMatches && input.OriginalModeKnown
            ? "restore"
            : "blocked";
    }

    // ---------------------------------------------------------------------
    // 5.1.1 Gaming Profile Contracts (reference/contracts_rede_jogos.py)
    // ---------------------------------------------------------------------

    public static bool EvaluateGameProfileGate(GameProfileGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!input.Identity || !input.SameSid || !input.Compatible || !input.Consent || !input.BaselineReady)
            return false;
        if (input.Protected || input.ExternalChangeDetected)
            return false;

        return string.Equals(input.TargetPriority, "Normal", StringComparison.Ordinal)
            || string.Equals(input.TargetPriority, "AboveNormal", StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // 5.5 Metrics Contracts (reference/contracts55.py)
    // ---------------------------------------------------------------------

    public static double? ComputeCpuDelta(CpuTimeSample? prev, CpuTimeSample? cur)
    {
        if (prev is null || cur is null)
            return null;

        if (cur.Idle < prev.Idle || cur.Kernel < prev.Kernel || cur.User < prev.User)
            return null;

        ulong dIdle = cur.Idle - prev.Idle;
        ulong dKernel = cur.Kernel - prev.Kernel;
        ulong dUser = cur.User - prev.User;
        ulong total = dKernel + dUser;

        if (total == 0 || dIdle > total)
            return null;

        return System.Math.Round(100.0 * (total - dIdle) / total, 2);
    }

    public static double? ComputeDiskActivePercent(double? idlePercent)
    {
        if (!idlePercent.HasValue || !double.IsFinite(idlePercent.Value))
            return null;
        if (idlePercent.Value < 0 || idlePercent.Value > 100)
            return null;

        return System.Math.Round(100.0 - idlePercent.Value, 1);
    }

    public static double? ComputeStorageUsedPercent(long totalBytes, long freeBytes)
    {
        if (totalBytes <= 0 || freeBytes < 0 || freeBytes > totalBytes)
            return null;

        return System.Math.Round(100.0 * (totalBytes - freeBytes) / totalBytes, 1);
    }

    public static double? ComputeGpuBusyPercent(IReadOnlyDictionary<string, double>? enginePercentages)
    {
        if (enginePercentages is null || enginePercentages.Count == 0)
            return null;

        double maxVal = 0;
        foreach (double val in enginePercentages.Values)
        {
            if (!double.IsFinite(val) || val < 0 || val > 100)
                return null;
            if (val > maxVal)
                maxVal = val;
        }
        return System.Math.Round(maxVal, 1);
    }

    public static bool CanPublishSnapshot(long lastSequence, long newSequence, double ageMs)
    {
        if (!double.IsFinite(ageMs))
            return false;
        return newSequence > lastSequence && ageMs >= 0 && ageMs <= FastMetricTtlMs;
    }

    // ---------------------------------------------------------------------
    // 5.5 Native CPU Boost Contracts (reference/contracts55.py)
    // ---------------------------------------------------------------------

    public static PowerProfileValues? ComposePowerProfile(
        PowerProfileValues oem,
        PowerProfileValues? existingManaged,
        string? energyMode,
        int? parkingMinAc,
        bool onAcPower,
        bool capabilityVerified,
        bool consent,
        bool homologated,
        bool sensorHealthy,
        bool conflictActive = false)
    {
        ArgumentNullException.ThrowIfNull(oem);
        if (!onAcPower || !capabilityVerified || !consent || !homologated || !sensorHealthy || conflictActive)
            return null;

        var current = existingManaged ?? oem;
        int minAc = current.MinAcPercent;
        int maxAc = current.MaxAcPercent;
        int eppAc = current.EppAc;
        int parkAc = current.ParkMinAcPercent;
        int boostModeAc = oem.BoostModeAc;
        int freqCapAc = current.FreqMaxCapMhzAc;

        if (energyMode is not null)
        {
            if (string.Equals(energyMode, "maximum", StringComparison.OrdinalIgnoreCase))
            {
                minAc = 100;
                maxAc = 100;
                eppAc = 0;
                // B05 fix: if active plan artificially disabled boost (0) or capped MHz (>0), restore factory OEM boost ceiling!
                boostModeAc = oem.BoostModeAc > 0 ? oem.BoostModeAc : 2;
                freqCapAc = 0;
            }
            else if (string.Equals(energyMode, "factory_boost", StringComparison.OrdinalIgnoreCase))
            {
                minAc = oem.MinAcPercent;
                maxAc = 100;
                eppAc = oem.EppAc;
                boostModeAc = oem.BoostModeAc > 0 ? oem.BoostModeAc : 2;
                freqCapAc = 0;
            }
            else if (string.Equals(energyMode, "adaptive", StringComparison.OrdinalIgnoreCase))
            {
                minAc = oem.MinAcPercent;
                maxAc = 100;
                eppAc = oem.EppAc;
                boostModeAc = oem.BoostModeAc;
            }
            else if (string.Equals(energyMode, "balanced", StringComparison.OrdinalIgnoreCase))
            {
                minAc = oem.MinAcPercent;
                maxAc = oem.MaxAcPercent;
                eppAc = oem.EppAc;
                boostModeAc = oem.BoostModeAc;
                freqCapAc = oem.FreqMaxCapMhzAc;
            }
            else
            {
                return null;
            }
        }

        if (parkingMinAc.HasValue)
        {
            if (parkingMinAc.Value < 0 || parkingMinAc.Value > 100)
                return null;
            parkAc = parkingMinAc.Value;
        }

        // Preserve DC settings unconditionally; boost stays strictly within documented factory limits
        return new PowerProfileValues(
            MinAcPercent: minAc,
            MaxAcPercent: maxAc,
            EppAc: eppAc,
            ParkMinAcPercent: parkAc,
            MinDcPercent: oem.MinDcPercent,
            MaxDcPercent: oem.MaxDcPercent,
            BoostModeAc: boostModeAc,
            FreqMaxCapMhzAc: freqCapAc);
    }

    public static PowerProfileValues? RestorePowerCas(
        PowerProfileValues current,
        PowerProfileValues appliedByIgnite,
        PowerProfileValues previousBeforeIgnite)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(appliedByIgnite);
        ArgumentNullException.ThrowIfNull(previousBeforeIgnite);

        return current == appliedByIgnite ? previousBeforeIgnite : null;
    }

    // ---------------------------------------------------------------------
    // 5.5 Independent Driver Feed & Install Contracts (reference/contracts55.py)
    // ---------------------------------------------------------------------

    public static bool EvaluateDriverFeedGate(DriverFeedGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Configured
            && input.SignatureValid
            && input.NotExpired
            && input.Sequence > input.LastSequence
            && !input.Revoked;
    }

    public static bool EvaluateDriverInstallGate(DriverInstallGateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        bool originOk;
        if (string.Equals(input.Source, "wua", StringComparison.OrdinalIgnoreCase))
        {
            originOk = input.WuaUsable;
        }
        else if (string.Equals(input.Source, "curated", StringComparison.OrdinalIgnoreCase))
        {
            originOk = input.FeedValid && IsAllowedHttpsDriverUrl(input.DownloadUrl, input.AllowedHosts);
        }
        else if (string.Equals(input.Source, "local", StringComparison.OrdinalIgnoreCase))
        {
            originOk = input.ImportVerified;
        }
        else
        {
            originOk = false;
        }

        return originOk
            && input.Identity
            && input.TrustValid
            && input.HashOk
            && input.RankValid
            && input.PolicyAllowed
            && input.BackupVerified
            && input.Consent
            && input.Homologated
            && input.TargetsEqual
            && !input.CriticalDevice
            && !input.GameOrLiveActive;
    }

    public static bool IsAllowedHttpsDriverUrl(string? url, IReadOnlyList<string>? allowedHosts)
    {
        if (string.IsNullOrWhiteSpace(url) || allowedHosts is null || allowedHosts.Count == 0)
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;

        if (uri.Port != 443)
            return false;

        return allowedHosts.Any(h => string.Equals(h, uri.Host, StringComparison.OrdinalIgnoreCase));
    }

    public static DriverInstallVerificationState VerifyDriverInstall(
        bool exitOk,
        string expectedVersion,
        string observedVersion,
        bool deviceHealthy,
        bool rebootRequired)
    {
        if (rebootRequired)
            return DriverInstallVerificationState.RestartRequired;

        if (exitOk
            && !string.IsNullOrWhiteSpace(expectedVersion)
            && string.Equals(expectedVersion, observedVersion, StringComparison.OrdinalIgnoreCase)
            && deviceHealthy)
        {
            return DriverInstallVerificationState.Verified;
        }

        return DriverInstallVerificationState.NotVerified;
    }

    public static bool CanRollbackDriver(
        bool backupVerified,
        bool sameDeviceIdentity,
        bool explicitConsent,
        bool conflictActive = false)
    {
        return backupVerified && sameDeviceIdentity && explicitConsent && !conflictActive;
    }

    // ---------------------------------------------------------------------
    // IP / Custom DNS Validation helper (AC154)
    // ---------------------------------------------------------------------

    public static bool IsValidCustomDnsIp(string? ipText, out System.Net.IPAddress? parsed, out string reason)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(ipText))
        {
            reason = "Endereço IP vazio.";
            return false;
        }

        // Reject zone-id tricks or whitespace/port suffix
        string trimmed = ipText.Trim();
        if (trimmed.Contains('%') || trimmed.Contains('/') || trimmed.Contains(' '))
        {
            reason = "Formato inválido (não informar zona, CIDR ou espaços).";
            return false;
        }

        if (!System.Net.IPAddress.TryParse(trimmed, out var ip))
        {
            reason = "Endereço IPv4/IPv6 inválido.";
            return false;
        }

        // P1-3 fix: reject IPv4-mapped IPv6 (e.g. ::ffff:127.0.0.1) and non-canonical shorthand IPv4 ("1.1", integer form)
        if (ip.IsIPv4MappedToIPv6)
        {
            reason = "Endereços IPv4 mapeados em IPv6 (::ffff:...) são bloqueados.";
            return false;
        }
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && trimmed.Split('.').Length != 4)
        {
            reason = "Endereço IPv4 deve usar notação canônica de 4 octetos (a.b.c.d).";
            return false;
        }

        // Reject unspecified (0.0.0.0 / ::), loopback, broadcast, multicast
        if (System.Net.IPAddress.Any.Equals(ip)
            || System.Net.IPAddress.IPv6Any.Equals(ip)
            || System.Net.IPAddress.None.Equals(ip)
            || System.Net.IPAddress.Broadcast.Equals(ip)
            || System.Net.IPAddress.IsLoopback(ip)
            || ip.IsIPv6Multicast)
        {
            reason = "Endereços não especificados, loopback, broadcast ou multicast são bloqueados.";
            return false;
        }

        byte[] bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            // IPv4 multicast 224.0.0.0/4 or reserved >= 240.0.0.0 or 0.x.x.x
            if (bytes[0] == 0 || bytes[0] >= 224)
            {
                reason = "Faixa IPv4 multicast ou reservada bloqueada.";
                return false;
            }
            // Reject 169.254.x.x APIPA link-local
            if (bytes[0] == 169 && bytes[1] == 254)
            {
                reason = "Endereço IPv4 link-local (APIPA) bloqueado.";
                return false;
            }
        }
        else if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
            {
                reason = "Endereço IPv6 link-local sem zona autorizada bloqueado.";
                return false;
            }
        }

        parsed = ip;
        reason = "OK";
        return true;
    }

    public static bool IsSafeServiceName(string? serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName) || serviceName.Length > 128)
            return false;
        return Regex.IsMatch(serviceName, @"^[A-Za-z0-9_\-\.]+$");
    }

    public static bool ValidateLocalScopePath(string? path, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Caminho vazio.";
            return false;
        }
        string t = path.Trim();
        if (t.Contains('\0') || t.Contains('\r') || t.Contains('\n'))
        {
            error = "Caracteres de controle proibidos no caminho.";
            return false;
        }
        if (t.Length < 3 || t.StartsWith(@"\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal))
        {
            error = "Caminho UNC ou curto inválido.";
            return false;
        }
        if (!char.IsAsciiLetter(t[0]) || t[1] != ':' || (t[2] != '\\' && t[2] != '/'))
        {
            error = "Somente caminhos absolutos locais com letra de unidade são permitidos.";
            return false;
        }
        if (t.IndexOf(':', 2) >= 0)
        {
            error = "Alternate Data Stream (ADS) bloqueado.";
            return false;
        }
        if (t.Contains("..", StringComparison.Ordinal))
        {
            error = "Path traversal ('..') bloqueado.";
            return false;
        }
        return true;
    }
}
