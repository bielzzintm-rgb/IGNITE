using System.Globalization;
using System.Text.RegularExpressions;

namespace Nexcore.Core.Contracts;

/// <summary>
/// Explicit UI and Action Ledger lifecycle states mandated by IGNITE 4.0 (Prompt Section 3 &amp; 5).
/// Eliminates ambiguous success toasts and preview-only stubs.
/// </summary>
public enum ActionLifecycleState
{
    Available,
    Unavailable,
    Analyzing,
    AwaitingConfirmation,
    Executing,
    Verified,
    PendingRestart,
    Persisted,
    Drifted,
    Failed,
    RolledBack,
    Blocked
}

public enum ActionDurability
{
    Volatile,           // Session / process lifetime only (e.g., process priority / CPU set)
    PersistedNative,    // Persisted natively by Windows (power plan, HKCU Run, WUA driver, uninstall)
    ReappliedByAgent    // Explicitly opt-in reapplied on logon/resume by IGNITE Session Agent (R1 only)
}

public sealed record VerifiedActionOutcome(
    string ActionId,
    Guid CorrelationId,
    ActionLifecycleState State,
    bool Executed,
    bool VerifiedByReadback,
    ActionDurability Durability,
    string Scope,
    string TargetKey,
    string? BeforeValue,
    string? AfterValue,
    string? SnapshotId,
    string Summary,
    string? BlockingReason = null,
    bool RequiresRestart = false,
    bool CanRollback = false)
{
    public string StateLabelPtBr => State switch
    {
        ActionLifecycleState.Available => "Disponível",
        ActionLifecycleState.Unavailable => "Indisponível",
        ActionLifecycleState.Analyzing => "Analisando",
        ActionLifecycleState.AwaitingConfirmation => "Confirmação",
        ActionLifecycleState.Executing => "Executando",
        ActionLifecycleState.Verified => "Verificado",
        ActionLifecycleState.PendingRestart => "Pendente de reinício",
        ActionLifecycleState.Persisted => "Persistido",
        ActionLifecycleState.Drifted => "Divergente",
        ActionLifecycleState.Failed => "Falhou",
        ActionLifecycleState.RolledBack => "Revertido",
        ActionLifecycleState.Blocked => "Bloqueado",
        _ => "Desconhecido"
    };
}

public sealed record BackgroundPolicyConfig(
    bool StartupDefault,
    bool ReapplyDefault,
    IReadOnlySet<string> ReapplyAllowed,
    IReadOnlySet<string> NeverReapply,
    IReadOnlyList<string> RequiredEvidenceKeys)
{
    public static BackgroundPolicyConfig Default => new(
        StartupDefault: false,
        ReapplyDefault: false,
        ReapplyAllowed: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "power.plan.switch",
            "power.profile.maximum",
            "power.parking.profile",
            "gaming.rules.apply"
        },
        NeverReapply: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "gpu.vendor.tuning.auto",
            "cpu.hardware.tuning.blocked",
            "drivers.update.selected",
            "drivers.missing.install",
            "apps.uninstall.official",
            "debloat.optional.feature",
            "storage.temp.confirmed",
            "app.update.install"
        },
        RequiredEvidenceKeys: ["opt_in", "ac_or_rule_ok", "no_conflict", "cas_matches", "journal_ok", "homologated"]);
}

public sealed record ReapplyEvidence(
    bool OptIn,
    bool AcOrRuleOk,
    bool NoConflict,
    bool CasMatches,
    bool JournalOk,
    bool Homologated);

public sealed record TuningPolicyConfig(
    IReadOnlySet<string> ApprovedOperations,
    IReadOnlyList<string> RequiredCapabilityKeys)
{
    public static TuningPolicyConfig DefaultFailClosed => new(
        ApprovedOperations: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        RequiredCapabilityKeys: ["official_sdk", "supported_gpu", "limits_read", "thermal_sensor", "rollback_verified", "homologated_hardware"]);
}

public sealed record GpuTuningCapabilityEvidence(
    string Operation,
    bool OfficialSdk,
    bool SupportedGpu,
    bool LimitsRead,
    bool ThermalSensor,
    bool RollbackVerified,
    bool HomologatedHardware,
    bool OnBoot = false,
    bool OneClick = false,
    bool Cpu = false,
    bool Manual = false,
    bool Firmware = false,
    bool ExplicitConsent = true,
    bool NoGameLive = true,
    bool RedistributionReview = true,
    bool DeviceDriverOsMatch = true,
    bool PostVerify = true);

public sealed record DriverPolicyConfig(
    IReadOnlySet<string> ApprovedInstallActions)
{
    public static DriverPolicyConfig DefaultFailClosed => new(
        new HashSet<string>(StringComparer.OrdinalIgnoreCase));
}

public sealed record DriverInstallEvidence(
    bool Present,
    bool OfferExact,
    bool Policy,
    bool Signed,
    bool Homologated,
    bool Consent,
    bool Journal,
    bool NoGameLive,
    bool OneItem,
    bool Firmware = false,
    bool Force = false,
    bool BootCritical = false,
    bool Ambiguous = false,
    bool AutoInstall = false);

public sealed record FrameMetricsV4(
    double Fps,
    double P99Ms,
    double OnePercentLowFps,
    bool Preliminary,
    int SampleCount);

public sealed record SemVerStable(int Major, int Minor, int Patch) : IComparable<SemVerStable>
{
    public int CompareTo(SemVerStable? other)
    {
        if (other is null) return 1;
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        return c != 0 ? c : Patch.CompareTo(other.Patch);
    }

    public static bool operator >(SemVerStable left, SemVerStable right) => left.CompareTo(right) > 0;
    public static bool operator <(SemVerStable left, SemVerStable right) => left.CompareTo(right) < 0;
    public static bool operator >=(SemVerStable left, SemVerStable right) => left.CompareTo(right) >= 0;
    public static bool operator <=(SemVerStable left, SemVerStable right) => left.CompareTo(right) <= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}

public sealed record UpdatePolicyConfig(
    bool Configured,
    string? FeedUrl,
    string? PinnedManifestKey,
    IReadOnlySet<string> AllowedHosts,
    IReadOnlyList<string> RequiredManifestFields,
    string Channel = "stable",
    bool AllowUnsignedDevInstaller = false)
{
    public static UpdatePolicyConfig DefaultUnconfigured => new(
        Configured: false,
        FeedUrl: null,
        PinnedManifestKey: null,
        AllowedHosts: new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com",
            "raw.githubusercontent.com"
        },
        RequiredManifestFields:
        [
            "schema", "version", "sequence", "channel", "rid", "min_os_build",
            "issued_utc", "expires_utc", "asset_name", "asset_url", "asset_size",
            "asset_sha256", "publisher_policy"
        ]);
}

public sealed record UpdateManifestV1(
    int Schema,
    string Version,
    int Sequence,
    string Channel,
    string Rid,
    int MinOsBuild,
    string IssuedUtc,
    string ExpiresUtc,
    string AssetName,
    string AssetUrl,
    long AssetSize,
    string AssetSha256,
    string PublisherPolicy,
    bool ExampleOnly = false,
    string? ReleaseNotes = null,
    string? SignatureBase64 = null);

public sealed record CurrentAppBuildInfo(
    string Version,
    int Sequence,
    string Channel,
    string Rid,
    int OsBuild,
    string PublisherPolicy);

public sealed record UpdateVerificationEvidence(
    bool DetachedSignature,
    bool AssetHashSize,
    bool Authenticode,
    bool PublisherMatch,
    bool ElevatedRecheck,
    bool Consent,
    bool HomologatedVm,
    bool NoGameLive);

public sealed record UpdateGateDecision(bool Allowed, string ReasonCode, string Detail);

/// <summary>
/// Faithful 1:1 C# production port of IGNITE 4.0 normative gates from reference/contracts_v4.py
/// (AC77–AC110). Pure, deterministic, fail-closed validation.
/// </summary>
public static partial class Ignite40Contracts
{
    // M-03 fix: strict \A...\z anchors and ASCII [0-9] (never match trailing \n or Unicode digits)
    [GeneratedRegex(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex SemVerRegex();

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex LowerHexSha256Regex();

    public static bool IsValidLowerHexSha256(string? hash) =>
        !string.IsNullOrWhiteSpace(hash) && LowerHexSha256Regex().IsMatch(hash);

    public static bool CanReapply(string actionId, BackgroundPolicyConfig policy, ReapplyEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(evidence);
        if (string.IsNullOrWhiteSpace(actionId)) return false;

        if (!policy.ReapplyAllowed.Contains(actionId)) return false;
        if (policy.NeverReapply.Contains(actionId)) return false;

        // H-14 fix: evaluate every required policy key dynamically + all core evidence bits
        foreach (string key in policy.RequiredEvidenceKeys)
        {
            bool passed = key switch
            {
                "opt_in" => evidence.OptIn,
                "ac_or_rule_ok" => evidence.AcOrRuleOk,
                "no_conflict" => evidence.NoConflict,
                "cas_matches" => evidence.CasMatches,
                "journal_ok" => evidence.JournalOk,
                "homologated" or "approved" => evidence.Homologated,
                "current_scope" or "identity" or "safe_class" => evidence.CasMatches && evidence.JournalOk,
                _ => false
            };
            if (!passed) return false;
        }

        return evidence.OptIn
            && evidence.AcOrRuleOk
            && evidence.NoConflict
            && evidence.CasMatches
            && evidence.JournalOk
            && evidence.Homologated;
    }

    public static bool IsGpuTuningAllowed(TuningPolicyConfig policy, GpuTuningCapabilityEvidence capability)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(capability);

        if (capability.OnBoot || capability.OneClick || capability.Cpu || capability.Manual || capability.Firmware)
        {
            return false;
        }

        // H-14 fix: enforce all catalog/tuning_policy.json capability gates including consent & no_game_live
        if (!capability.OfficialSdk || !capability.SupportedGpu || !capability.LimitsRead ||
            !capability.ThermalSensor || !capability.RollbackVerified || !capability.HomologatedHardware ||
            !capability.ExplicitConsent || !capability.NoGameLive || !capability.RedistributionReview ||
            !capability.DeviceDriverOsMatch || !capability.PostVerify)
        {
            return false;
        }

        foreach (string key in policy.RequiredCapabilityKeys)
        {
            bool ok = key switch
            {
                "official_sdk" => capability.OfficialSdk,
                "supported_gpu" => capability.SupportedGpu,
                "limits_read" => capability.LimitsRead,
                "thermal_sensor" => capability.ThermalSensor,
                "rollback_verified" => capability.RollbackVerified,
                "homologated_hardware" => capability.HomologatedHardware,
                "explicit_consent" => capability.ExplicitConsent,
                "no_game_live" => capability.NoGameLive,
                "redistribution_review" => capability.RedistributionReview,
                "device_driver_os_match" => capability.DeviceDriverOsMatch,
                "post_verify" => capability.PostVerify,
                _ => false
            };
            if (!ok) return false;
        }

        bool validOp = string.Equals(capability.Operation, "official_gpu_preset", StringComparison.Ordinal)
            || string.Equals(capability.Operation, "official_gpu_auto", StringComparison.Ordinal);

        return validOp && policy.ApprovedOperations.Contains(capability.Operation);
    }

    public static bool CanInstallDriver(DriverInstallEvidence evidence, DriverPolicyConfig policy)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(policy);

        if (!policy.ApprovedInstallActions.Contains("drivers.update.selected")) return false;
        if (evidence.Firmware || evidence.Force || evidence.BootCritical || evidence.Ambiguous || evidence.AutoInstall)
        {
            return false;
        }

        return evidence.Present
            && evidence.OfferExact
            && evidence.Policy
            && evidence.Signed
            && evidence.Homologated
            && evidence.Consent
            && evidence.Journal
            && evidence.NoGameLive
            && evidence.OneItem;
    }

    public static FrameMetricsV4? CalculateFramesV4(IReadOnlyList<double> intervalsMs)
    {
        if (intervalsMs is null || intervalsMs.Count < 2) return null;

        var sorted = new double[intervalsMs.Count];
        double sum = 0;
        for (int i = 0; i < intervalsMs.Count; i++)
        {
            double x = intervalsMs[i];
            if (!double.IsFinite(x) || x <= 0) return null;
            sorted[i] = x;
            sum += x;
        }

        Array.Sort(sorted);
        int n = sorted.Length;
        double fps = 1000.0 * n / sum;
        int p99Index = (int)System.Math.Ceiling(n * 0.99) - 1;
        double p99 = sorted[System.Math.Clamp(p99Index, 0, n - 1)];

        int worstCount = System.Math.Max(1, (int)System.Math.Ceiling(n * 0.01));
        double worstSum = 0;
        for (int i = n - worstCount; i < n; i++)
        {
            worstSum += sorted[i];
        }
        double onePercentLow = 1000.0 / (worstSum / worstCount);

        return new FrameMetricsV4(fps, p99, onePercentLow, Preliminary: n < 1000, SampleCount: n);
    }

    public static SemVerStable? ParseSemVerStable(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var m = SemVerRegex().Match(version);
        if (!m.Success) return null;

        if (!int.TryParse(m.Groups[1].Value, out int major) ||
            !int.TryParse(m.Groups[2].Value, out int minor) ||
            !int.TryParse(m.Groups[3].Value, out int patch))
        {
            return null;
        }

        return new SemVerStable(major, minor, patch);
    }

    public static UpdateGateDecision EvaluateUpdateManifest(
        UpdateManifestV1 manifest,
        CurrentAppBuildInfo current,
        DateTimeOffset nowUtc,
        UpdateVerificationEvidence verification,
        UpdatePolicyConfig policy)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(verification);
        ArgumentNullException.ThrowIfNull(policy);

        if (!policy.Configured || string.IsNullOrWhiteSpace(policy.PinnedManifestKey))
        {
            return new UpdateGateDecision(false, "CHANNEL_NOT_CONFIGURED", "Canal oficial de atualizações ou chave pública pinada não configurado.");
        }

        if (!verification.DetachedSignature) return new UpdateGateDecision(false, "BAD_DETACHED_SIGNATURE", "Assinatura destacada do manifesto inválida ou ausente.");
        if (!verification.AssetHashSize) return new UpdateGateDecision(false, "BAD_ASSET_HASH_SIZE", "SHA-256 ou tamanho do instalador divergente.");
        if (!verification.Authenticode) return new UpdateGateDecision(false, "BAD_AUTHENTICODE", "Assinatura Authenticode do instalador inválida.");
        if (!verification.PublisherMatch) return new UpdateGateDecision(false, "PUBLISHER_MISMATCH", "Publicador do certificado não corresponde à política.");
        if (!verification.ElevatedRecheck) return new UpdateGateDecision(false, "MISSING_ELEVATED_RECHECK", "Revalidação elevada do instalador não concluída.");
        if (!verification.Consent) return new UpdateGateDecision(false, "NO_CONSENT", "Confirmação explícita do usuário ausente.");
        if (!verification.HomologatedVm) return new UpdateGateDecision(false, "NOT_HOMOLOGATED_VM", "Fluxo de instalação ainda não homologado em VM limpa.");
        if (!verification.NoGameLive) return new UpdateGateDecision(false, "GAME_OR_LIVE_ACTIVE", "Jogo ou transmissão ativa detectada; instalação adiada.");

        if (manifest.ExampleOnly || manifest.Schema != 1)
        {
            return new UpdateGateDecision(false, "INVALID_SCHEMA_OR_EXAMPLE", "Manifesto de exemplo ou schema diferente de 1 rejeitado.");
        }

        var targetVer = ParseSemVerStable(manifest.Version);
        var currentVer = ParseSemVerStable(current.Version);
        if (targetVer is null || currentVer is null || targetVer <= currentVer)
        {
            return new UpdateGateDecision(false, "VERSION_NOT_NEWER", "Versão do manifesto não é SemVer estável superior à atual (anti-downgrade).");
        }

        if (manifest.Sequence <= current.Sequence)
        {
            return new UpdateGateDecision(false, "SEQUENCE_REPLAY", "Sequência monotônica não é superior à atual (anti-replay).");
        }

        if (!string.Equals(manifest.Channel, current.Channel, StringComparison.Ordinal))
        {
            return new UpdateGateDecision(false, "CHANNEL_MISMATCH", $"Canal '{manifest.Channel}' difere do canal atual '{current.Channel}'.");
        }

        if (!string.Equals(manifest.Rid, current.Rid, StringComparison.Ordinal))
        {
            return new UpdateGateDecision(false, "RID_MISMATCH", $"Arquitetura/RID '{manifest.Rid}' difere de '{current.Rid}'.");
        }

        if (manifest.MinOsBuild > current.OsBuild)
        {
            return new UpdateGateDecision(false, "OS_BUILD_TOO_OLD", $"Requer Windows build {manifest.MinOsBuild} (atual: {current.OsBuild}).");
        }

        if (manifest.AssetSize <= 0 || string.IsNullOrWhiteSpace(manifest.AssetSha256) || !LowerHexSha256Regex().IsMatch(manifest.AssetSha256))
        {
            return new UpdateGateDecision(false, "INVALID_ASSET_METADATA", "asset_size ou asset_sha256 (hex minúsculo 64 chars) inválido.");
        }

        // M-03 fix: invariant ISO-8601 parsing requiring explicit timezone offset/Z
        if (!TryParseIsoUtcTimestamp(manifest.IssuedUtc, out var issuedUtc) ||
            !TryParseIsoUtcTimestamp(manifest.ExpiresUtc, out var expiresUtc) ||
            !(issuedUtc <= nowUtc && nowUtc < expiresUtc))
        {
            return new UpdateGateDecision(false, "MANIFEST_EXPIRED_OR_FUTURE", "Manifesto fora da janela de validade temporal (issued_utc <= now < expires_utc).");
        }

        if (!Uri.TryCreate(manifest.AssetUrl, UriKind.Absolute, out var assetUri) ||
            !string.Equals(assetUri.Scheme, "https", StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(assetUri.UserInfo) ||
            !policy.AllowedHosts.Contains(assetUri.Host) ||
            (assetUri.Port != 443 && !assetUri.IsDefaultPort))
        {
            return new UpdateGateDecision(false, "DISALLOWED_ASSET_URL", "asset_url deve ser HTTPS (porta 443), sem credenciais e em host oficial allowlisted.");
        }

        if (!string.Equals(manifest.AssetName, "IGNITE_Setup_x64.exe", StringComparison.Ordinal))
        {
            return new UpdateGateDecision(false, "INVALID_ASSET_NAME", "asset_name deve ser exatamente 'IGNITE_Setup_x64.exe'.");
        }

        if (!string.Equals(manifest.PublisherPolicy, current.PublisherPolicy, StringComparison.Ordinal))
        {
            return new UpdateGateDecision(false, "PUBLISHER_POLICY_MISMATCH", "publisher_policy diverge da política do aplicativo instalado.");
        }

        return new UpdateGateDecision(true, "ALLOWED", $"Manifesto {manifest.Version} (seq {manifest.Sequence}) aprovado em todos os portões.");
    }

    private static bool TryParseIsoUtcTimestamp(string? raw, out DateTimeOffset dto)
    {
        dto = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        // Require explicit UTC 'Z' or numeric offset (+HH:MM / -HH:MM) to avoid local-timezone drift
        bool hasExplicitZone = raw.EndsWith("Z", StringComparison.OrdinalIgnoreCase) ||
            (raw.Length >= 6 && (raw[^6] is '+' or '-') && raw[^3] == ':');
        if (!hasExplicitZone) return false;
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dto);
    }
}
