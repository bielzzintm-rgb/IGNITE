using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Core.Safety;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record UpdateCheckResult(
    bool ChannelConfigured,
    bool UpdateAvailable,
    ActionLifecycleState State,
    string ReasonCode,
    UpdateManifestV1? Manifest,
    string Summary);

public sealed record UpdateDownloadProgress(
    long BytesDownloaded,
    long TotalBytes,
    double Percent,
    string StatusText);

public sealed record UpdateStageResult(
    bool Succeeded,
    ActionLifecycleState State,
    string ReasonCode,
    string? StagedInstallerPath,
    string? ComputedSha256,
    bool AuthenticodeValid,
    bool PublisherMatched,
    string? BackupDatabasePath,
    string Summary);

/// <summary>
/// Full cryptographic IGNITE 4.0 In-App Update Engine (F25, docs/07_ATUALIZACAO_IN_APP.md, AC96-AC104).
/// Hardened against C-01, C-02, H-08, M-03, M-04, L-06:
/// 1) Returns "Canal não configurado" cleanly when policy.Configured == false or FeedUrl == null.
/// 2) Verifies detached cryptographic signature (RSA-PSS SHA-256 or ECDSA P-256/P-384 SHA-256) over EXACT manifest bytes.
/// 3) Bounded streaming reads (256 KiB manifest, 16 KiB .sig) + strict SemVer, monotonic sequence, HTTPS host allowlist, redirect validation.
/// 4) Re-validates manifest fields, SemVer path safety, overflow-safe disk check, and full ancestor anti-reparse BEFORE creating/ACLing staging.
/// 5) Native Win32 WinVerifyTrust with WTD_REVOKE_WHOLECHAIN + WTHelper signer cert extraction BEFORE WTD_STATEACTION_CLOSE + exact DN publisher match.
/// 6) Consistent SQLite Online Backup API snapshot of recovery DB before install handoff.
/// </summary>
public sealed class AppUpdaterService : IDisposable
{
    private const int MaxManifestBytes = 256 * 1024;
    private const int MaxSignatureBytes = 16 * 1024;
    private const long MaxInstallerBytes = 512L * 1024 * 1024; // 512 MiB hard cap

    private static readonly Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_WHOLECHAIN = 1;
    private const uint WTD_REVOCATION_CHECK_CHAIN = 0x00000040;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_VERIFY = 1;
    private const uint WTD_STATEACTION_CLOSE = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public nint hFile;
        public nint pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public nint pPolicyCallbackData;
        public nint pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public nint pFile;
        public uint dwStateAction;
        public nint hWVTStateData;
        public string? pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CRYPT_PROVIDER_SGNR_PARTIAL
    {
        public uint cbStruct;
        public long sftVerifyAsOf;
        public uint csCertChain;
        public nint pasCertChain; // CRYPT_PROVIDER_CERT*
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CRYPT_PROVIDER_CERT_PARTIAL
    {
        public uint cbStruct;
        public nint pCert; // PCCERT_CONTEXT
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperProvDataFromStateData(nint hStateData);

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern nint WTHelperGetProvSignerFromChain(nint pProvData, uint idxSigner, [MarshalAs(UnmanagedType.Bool)] bool fCounterSigner, uint idxCounterSigner);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly UpdatePolicyConfig _policy;
    private readonly CurrentAppBuildInfo _currentBuild;
    private readonly RecoveryJournalStore _journal;
    private readonly string _stagingRoot;
    private readonly bool _allowLoopbackHttpForTesting;

    public UpdatePolicyConfig Policy => _policy;
    public CurrentAppBuildInfo CurrentBuild => _currentBuild;

    public AppUpdaterService(
        RecoveryJournalStore journal,
        UpdatePolicyConfig? policy = null,
        CurrentAppBuildInfo? currentBuild = null,
        HttpClient? httpClient = null,
        string? stagingRoot = null,
        bool allowLoopbackHttpForTesting = false)
    {
        _journal = journal;
        _policy = policy ?? LoadChannelConfigFromAppDirectory();
        _currentBuild = currentBuild ?? new CurrentAppBuildInfo(
            Version: "6.0.3",
            Sequence: 7,
            Channel: string.IsNullOrWhiteSpace(_policy.Channel) ? "stable" : _policy.Channel,
            Rid: "win-x64",
            OsBuild: Environment.OSVersion.Version.Build,
            PublisherPolicy: "CN=IGNITE Project");
        _stagingRoot = stagingRoot ?? Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "updates", "staging");
        _allowLoopbackHttpForTesting = allowLoopbackHttpForTesting;

        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectTimeout = TimeSpan.FromSeconds(10)
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd($"IGNITE/{_currentBuild.Version} ({_currentBuild.Rid})");
            _ownsHttp = true;
        }
    }

    /// <summary>
    /// Verifies a detached cryptographic signature (ECDSA P-256/P-384 SHA-256 or RSA-PSS SHA-256)
    /// over exact raw UTF-8 manifest bytes using the pinned PEM public key (L-06: no legacy PKCS1 v1.5).
    /// </summary>
    public static bool VerifyDetachedSignature(byte[] exactManifestBytes, string? signatureBase64, string? pinnedPublicKeyPem)
    {
        if (exactManifestBytes is null || exactManifestBytes.Length == 0 ||
            string.IsNullOrWhiteSpace(signatureBase64) || string.IsNullOrWhiteSpace(pinnedPublicKeyPem))
        {
            return false;
        }

        byte[] signature;
        try { signature = Convert.FromBase64String(signatureBase64.Trim()); }
        catch { return false; }

        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pinnedPublicKeyPem);
            if (ecdsa.VerifyData(exactManifestBytes, signature, HashAlgorithmName.SHA256))
            {
                return true;
            }
        }
        catch { /* try RSA-PSS */ }

        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(pinnedPublicKeyPem);
            if (rsa.VerifyData(exactManifestBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            {
                return true;
            }
        }
        catch { /* invalid key or signature */ }

        return false;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(
        DateTimeOffset? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (!_policy.Configured || string.IsNullOrWhiteSpace(_policy.FeedUrl) || string.IsNullOrWhiteSpace(_policy.PinnedManifestKey))
        {
            return new UpdateCheckResult(
                ChannelConfigured: false,
                UpdateAvailable: false,
                State: ActionLifecycleState.Unavailable,
                ReasonCode: "CHANNEL_NOT_CONFIGURED",
                Manifest: null,
                Summary: "Canal não configurado neste build de desenvolvimento (feed_url e chave pública pinada ausentes).");
        }

        if (!IsAllowedUri(_policy.FeedUrl, out var feedUri))
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Blocked, "DISALLOWED_FEED_URL", null,
                "URL do feed de atualizações rejeitada pela allowlist de origens HTTPS.");
        }

        try
        {
            using var manifestResp = await SendValidatedGetAsync(feedUri!, cancellationToken).ConfigureAwait(false);
            if (!manifestResp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(true, false, ActionLifecycleState.Failed, "HTTP_MANIFEST_ERROR", null,
                    $"Servidor de atualizações retornou HTTP {(int)manifestResp.StatusCode}.");
            }

            // M-04 fix: bounded streaming read prevents OOM DoS
            byte[]? rawManifest = await ReadBoundedBytesAsync(manifestResp.Content, MaxManifestBytes, cancellationToken).ConfigureAwait(false);
            if (rawManifest is null || rawManifest.Length == 0)
            {
                return new UpdateCheckResult(true, false, ActionLifecycleState.Blocked, "INVALID_MANIFEST_SIZE", null,
                    "Manifesto vazio ou excede limite de 256 KiB.");
            }

            string? sigB64 = null;
            if (manifestResp.Headers.TryGetValues("X-Ignite-Signature", out var headerVals))
            {
                sigB64 = headerVals.FirstOrDefault();
            }
            if (string.IsNullOrWhiteSpace(sigB64))
            {
                var sigBuilder = new UriBuilder(feedUri!) { Path = feedUri!.AbsolutePath + ".sig" };
                if (IsAllowedUri(sigBuilder.Uri.ToString(), out var sigUri))
                {
                    using var sigResp = await SendValidatedGetAsync(sigUri!, cancellationToken).ConfigureAwait(false);
                    if (sigResp.IsSuccessStatusCode)
                    {
                        byte[]? sigBytes = await ReadBoundedBytesAsync(sigResp.Content, MaxSignatureBytes, cancellationToken).ConfigureAwait(false);
                        if (sigBytes is not null) sigB64 = Encoding.UTF8.GetString(sigBytes).Trim();
                    }
                }
            }

            return EvaluateDownloadedManifestBytes(rawManifest, sigB64, nowUtc ?? DateTimeOffset.UtcNow);
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Unavailable, "OFFLINE_OR_NETWORK_ERROR", null,
                $"Sem conexão com o canal de atualizações: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Unavailable, "TIMEOUT_OR_CANCELLED", null,
                "Verificação de atualização cancelada ou tempo esgotado.");
        }
    }

    public UpdateCheckResult EvaluateDownloadedManifestBytes(
        byte[] exactManifestBytes,
        string? detachedSignatureBase64,
        DateTimeOffset nowUtc)
    {
        bool sigValid = VerifyDetachedSignature(exactManifestBytes, detachedSignatureBase64, _policy.PinnedManifestKey);
        if (!sigValid)
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Blocked, "BAD_DETACHED_SIGNATURE", null,
                "Assinatura criptográfica destacada do manifesto é inválida ou adulterada; atualização rejeitada.");
        }

        UpdateManifestV1? manifest;
        try
        {
            manifest = ParseStrictManifest(exactManifestBytes);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Blocked, "MALFORMED_MANIFEST", null,
                $"Manifesto JSON malformado: {ex.Message}");
        }

        if (manifest is null)
        {
            return new UpdateCheckResult(true, false, ActionLifecycleState.Blocked, "NULL_MANIFEST", null,
                "Manifesto nulo rejeitado.");
        }

        var checkEvidence = new UpdateVerificationEvidence(
            DetachedSignature: true, AssetHashSize: true, Authenticode: true, PublisherMatch: true,
            ElevatedRecheck: true, Consent: true, HomologatedVm: true, NoGameLive: true);

        UpdateGateDecision decision = EvaluateManifestWithOptionalLoopbackTest(manifest, nowUtc, checkEvidence);
        if (!decision.Allowed)
        {
            bool isAlreadyLatest = decision.ReasonCode == "VERSION_NOT_NEWER" &&
                Ignite40Contracts.ParseSemVerStable(manifest.Version) is { } mv &&
                Ignite40Contracts.ParseSemVerStable(_currentBuild.Version) is { } cv &&
                mv.CompareTo(cv) == 0;

            return new UpdateCheckResult(
                true, false,
                isAlreadyLatest ? ActionLifecycleState.Verified : ActionLifecycleState.Blocked,
                isAlreadyLatest ? "UP_TO_DATE" : decision.ReasonCode,
                manifest,
                isAlreadyLatest ? $"IGNITE {_currentBuild.Version} já está na versão mais recente." : decision.Detail);
        }

        return new UpdateCheckResult(
            true, true, ActionLifecycleState.Available, "UPDATE_AVAILABLE", manifest,
            $"Nova versão disponível: IGNITE {manifest.Version} (seq {manifest.Sequence}, {manifest.AssetSize / (1024.0 * 1024.0):F1} MB).");
    }

    /// <summary>
    /// Loads read-only update channel policy from config/update_channel.json next to IGNITE.exe.
    /// Never reads pinned keys from user-writable %LOCALAPPDATA% to prevent local key substitution.
    /// Falls back cleanly to DefaultUnconfigured when unconfigured or invalid.
    /// </summary>
    public static UpdatePolicyConfig LoadChannelConfigFromAppDirectory(string? baseDirectory = null)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
            string cfgPath = Path.Combine(root, "config", "update_channel.json");
            if (!File.Exists(cfgPath))
                return UpdatePolicyConfig.DefaultUnconfigured;

            var fi = new FileInfo(cfgPath);
            if (fi.Length == 0 || fi.Length > 64 * 1024)
                return UpdatePolicyConfig.DefaultUnconfigured;

            using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object)
                return UpdatePolicyConfig.DefaultUnconfigured;

            bool configured = r.TryGetProperty("configured", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.True;
            string? feedUrl = r.TryGetProperty("feed_url", out var urlEl) && urlEl.ValueKind == JsonValueKind.String ? urlEl.GetString() : null;
            string? pinnedKey = r.TryGetProperty("pinned_manifest_key", out var keyEl) && keyEl.ValueKind == JsonValueKind.String ? keyEl.GetString() : null;
            string channel = r.TryGetProperty("channel", out var chEl) && chEl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(chEl.GetString())
                ? chEl.GetString()!.Trim().ToLowerInvariant()
                : "stable";
            bool allowUnsignedDev = string.Equals(channel, "dev", StringComparison.OrdinalIgnoreCase)
                && r.TryGetProperty("allow_unsigned_dev_installer", out var devEl)
                && devEl.ValueKind == JsonValueKind.True;

            var allowed = new HashSet<string>(UpdatePolicyConfig.DefaultUnconfigured.AllowedHosts, StringComparer.OrdinalIgnoreCase);
            if (r.TryGetProperty("allowed_hosts", out var hostsEl) && hostsEl.ValueKind == JsonValueKind.Array)
            {
                var custom = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in hostsEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        custom.Add(item.GetString()!.Trim());
                }
                if (custom.Count > 0)
                    allowed = custom;
            }

            if (!configured || string.IsNullOrWhiteSpace(feedUrl) || string.IsNullOrWhiteSpace(pinnedKey))
                return UpdatePolicyConfig.DefaultUnconfigured with { Channel = channel, AllowedHosts = allowed };

            return new UpdatePolicyConfig(
                Configured: true,
                FeedUrl: feedUrl.Trim(),
                PinnedManifestKey: pinnedKey.Trim(),
                AllowedHosts: allowed,
                RequiredManifestFields: UpdatePolicyConfig.DefaultUnconfigured.RequiredManifestFields,
                Channel: channel,
                AllowUnsignedDevInstaller: allowUnsignedDev);
        }
        catch
        {
            return UpdatePolicyConfig.DefaultUnconfigured;
        }
    }

    /// <summary>
    /// Public production staging entry point: ALWAYS enforces native WinVerifyTrust Authenticode + exact PublisherPolicy match on stable channel (C-01).
    /// Only permits ECDSA+SHA256 unsigned dev staging when BOTH channel == "dev" AND read-only policy explicitly sets allow_unsigned_dev_installer=true.
    /// </summary>
    public Task<UpdateStageResult> DownloadAndVerifyStageAsync(
        UpdateManifestV1 manifest,
        bool explicitUserConsent,
        bool noGameOrLiveActive,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        bool requireAuthenticode = !(_policy.AllowUnsignedDevInstaller
            && string.Equals(_currentBuild.Channel, "dev", StringComparison.OrdinalIgnoreCase));
        return DownloadAndVerifyStageInternalAsync(manifest, explicitUserConsent, noGameOrLiveActive,
            requireAuthenticode: requireAuthenticode, expectedPublisherPolicy: _currentBuild.PublisherPolicy,
            progress: progress, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Launches a previously verified staged installer after explicit user confirmation.
    /// Rejects paths outside staging root or containing reparse points.
    /// </summary>
    public (bool Launched, string Message) LaunchVerifiedStagedInstaller(string? stagedInstallerPath, bool explicitUserConsent)
    {
        if (!explicitUserConsent)
            return (false, "Confirmação explícita obrigatória antes de abrir o instalador.");
        if (string.IsNullOrWhiteSpace(stagedInstallerPath) || !File.Exists(stagedInstallerPath))
            return (false, "Instalador verificado não encontrado na pasta de staging.");

        string fullStaging = Path.GetFullPath(_stagingRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string fullTarget = Path.GetFullPath(stagedInstallerPath);
        if (!fullTarget.StartsWith(fullStaging, StringComparison.OrdinalIgnoreCase) ||
            !fullTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            HasReparsePointInPathOrAncestors(fullTarget))
        {
            return (false, "Caminho do instalador rejeitado pela política de segurança de staging.");
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(fullTarget) { UseShellExecute = true });
            return (true, $"Instalador iniciado com segurança: {Path.GetFileName(fullTarget)}");
        }
        catch (Exception ex)
        {
            return (false, $"Falha ao iniciar o instalador: {ex.Message}");
        }
    }

    /// <summary>
    /// Internal test hook allowing Security test suite to verify SHA-256 + Online SQLite Backup with unsigned synthetic payloads
    /// without exposing an Authenticode opt-out flag on the public API (C-01 fix).
    /// </summary>
    internal async Task<UpdateStageResult> DownloadAndVerifyStageInternalAsync(
        UpdateManifestV1 manifest,
        bool explicitUserConsent,
        bool noGameOrLiveActive,
        bool requireAuthenticode,
        string? expectedPublisherPolicy = null,
        DateTimeOffset? nowUtc = null,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);

        if (!explicitUserConsent)
        {
            return new UpdateStageResult(false, ActionLifecycleState.AwaitingConfirmation, "NO_CONSENT",
                null, null, false, false, null, "Confirmação explícita obrigatória para baixar/instalar atualização.");
        }

        if (!noGameOrLiveActive)
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "GAME_OR_LIVE_ACTIVE",
                null, null, false, false, null, "Atualização adiada: jogo ou transmissão ativa detectada.");
        }

        // C-02 fix: re-validate SemVer, size cap, SHA-256 format, version > current, sequence > current, and window!
        var parsedVer = Ignite40Contracts.ParseSemVerStable(manifest.Version);
        var currentVer = Ignite40Contracts.ParseSemVerStable(_currentBuild.Version);
        if (manifest.ExampleOnly || manifest.Schema != 1 || parsedVer is null || currentVer is null || parsedVer <= currentVer)
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "INVALID_OR_DOWNGRADE_MANIFEST",
                null, null, false, false, null, "Manifesto inválido, de exemplo ou tentativa de downgrade rejeitada.");
        }

        if (manifest.Sequence <= _currentBuild.Sequence ||
            manifest.AssetSize <= 0 || manifest.AssetSize > MaxInstallerBytes ||
            !Ignite40Contracts.IsValidLowerHexSha256(manifest.AssetSha256))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "INVALID_ASSET_METADATA",
                null, null, false, false, null, "Metadados do ativo (sequence, asset_size ou asset_sha256) inválidos.");
        }

        if (!IsAllowedUri(manifest.AssetUrl, out var assetUri))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "DISALLOWED_ASSET_URL",
                null, null, false, false, null, "URL do instalador rejeitada pela allowlist de origens.");
        }

        // H-08 fix: check ALL existing ancestors for ReparsePoint BEFORE CreateDirectory / SetAccessControl!
        if (HasReparsePointInPathOrAncestors(_stagingRoot))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "REPARSE_STAGING_BLOCKED",
                null, null, false, false, null, "Diretório de staging ou ancestral é um reparse point / symlink; operação bloqueada.");
        }

        if (!TryEnsureHardenedStagingDirectory(_stagingRoot, out string aclError))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "STAGING_ACL_FAILED",
                null, null, false, false, null, $"Falha ao aplicar ACL restrita no staging: {aclError}");
        }

        // Overflow-safe disk space check (require 3x asset size)
        try
        {
            string? driveRoot = Path.GetPathRoot(Path.GetFullPath(_stagingRoot));
            if (!string.IsNullOrWhiteSpace(driveRoot))
            {
                var drive = new DriveInfo(driveRoot);
                long requiredBytes = checked(manifest.AssetSize * 3L);
                if (drive.AvailableFreeSpace < requiredBytes)
                {
                    return new UpdateStageResult(false, ActionLifecycleState.Blocked, "INSUFFICIENT_DISK_SPACE",
                        null, null, false, false, null, "Espaço livre em disco insuficiente para staging seguro.");
                }
            }
        }
        catch (OverflowException)
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "INVALID_ASSET_SIZE_OVERFLOW",
                null, null, false, false, null, "asset_size excede limite seguro.");
        }
        catch { /* continue if drive query unavailable */ }

        if (!string.Equals(manifest.AssetName, "IGNITE_Setup_x64.exe", StringComparison.Ordinal))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "INVALID_ASSET_NAME",
                null, null, false, false, null, "Nome de ativo inválido.");
        }

        // C-02 fix: use canonical parsed SemVer string + strict containment verification!
        string tempPath = Path.Combine(_stagingRoot, $"IGNITE_Setup_x64.{Guid.NewGuid():N}.downloading");
        string finalPath = Path.Combine(_stagingRoot, $"IGNITE_{parsedVer}_IGNITE_Setup_x64.exe");
        if (!SafetyPolicy.IsSafeContainedPath(finalPath, [_stagingRoot]) || HasReparsePointInPathOrAncestors(finalPath))
        {
            return new UpdateStageResult(false, ActionLifecycleState.Blocked, "UNSAFE_STAGING_PATH",
                null, null, false, false, null, "Caminho de staging rejeitado por contenção ou reparse point.");
        }

        try
        {
            using var resp = await SendValidatedGetAsync(assetUri!, cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateStageResult(false, ActionLifecycleState.Failed, "HTTP_DOWNLOAD_ERROR",
                    null, null, false, false, null, $"Falha HTTP {(int)resp.StatusCode} ao baixar instalador.");
            }

            long downloaded = 0;
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var fileStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    downloaded += read;
                    if (downloaded > manifest.AssetSize)
                    {
                        throw new InvalidOperationException("Download excedeu asset_size declarado no manifesto.");
                    }
                    hasher.AppendData(buffer, 0, read);
                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    double pct = manifest.AssetSize > 0 ? downloaded * 100.0 / manifest.AssetSize : 0;
                    progress?.Report(new UpdateDownloadProgress(downloaded, manifest.AssetSize, pct,
                        $"Baixando {downloaded / (1024.0 * 1024.0):F1} / {manifest.AssetSize / (1024.0 * 1024.0):F1} MB"));
                }
            }

            string computedSha = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
            if (downloaded != manifest.AssetSize || !string.Equals(computedSha, manifest.AssetSha256, StringComparison.Ordinal))
            {
                TryDeleteSafe(tempPath);
                return new UpdateStageResult(false, ActionLifecycleState.Blocked, "HASH_OR_SIZE_MISMATCH",
                    null, computedSha, false, false, null,
                    $"Integridade falhou: tamanho={downloaded}/{manifest.AssetSize}, sha256={computedSha[..12]}… != {manifest.AssetSha256[..12]}…");
            }

            if (File.Exists(finalPath))
            {
                if (new FileInfo(finalPath).Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    TryDeleteSafe(tempPath);
                    return new UpdateStageResult(false, ActionLifecycleState.Blocked, "REPARSE_TARGET_BLOCKED",
                        null, null, false, false, null, "Alvo final em staging é reparse point; bloqueado.");
                }
                TryDeleteSafe(finalPath);
            }
            File.Move(tempPath, finalPath, overwrite: true);

            // C-01 fix: native WinVerifyTrust (with chain revocation check) + WTHelper signer cert extraction BEFORE close + exact DN match
            string effectivePublisher = expectedPublisherPolicy ?? _currentBuild.PublisherPolicy;
            var (authOk, pubOk, authDetail) = VerifyAuthenticodeAndPublisher(finalPath, effectivePublisher);
            if (requireAuthenticode && (!authOk || !pubOk))
            {
                TryDeleteSafe(finalPath);
                return new UpdateStageResult(false, ActionLifecycleState.Blocked,
                    !authOk ? "AUTHENTICODE_FAILED" : "PUBLISHER_MISMATCH",
                    null, computedSha, authOk, pubOk, null,
                    $"Verificação Authenticode rejeitou o instalador: {authDetail}");
            }

            // Mandatory consistent SQLite Online Backup before install handoff (AC97)
            string backupDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "backups");
            string backupDbPath = Path.Combine(backupDir, $"pre_update_{parsedVer}_{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss}.db");
            _journal.BackupDatabaseTo(backupDbPath);

            var corr = Guid.NewGuid();
            _journal.AppendJournal(corr, "app.update.download", OperationState.Verified, null,
                $"Instalador {parsedVer} validado em staging (SHA-256={computedSha[..12]}…, Authenticode={authOk}, Publisher={pubOk}, Backup={Path.GetFileName(backupDbPath)}).");

            return new UpdateStageResult(true, ActionLifecycleState.Verified, "STAGED_AND_VERIFIED",
                finalPath, computedSha, authOk, pubOk, backupDbPath,
                $"Instalador IGNITE {parsedVer} verificado (SHA-256 + backup SQLite prontos).");
        }
        catch (OperationCanceledException)
        {
            TryDeleteSafe(tempPath);
            return new UpdateStageResult(false, ActionLifecycleState.Unavailable, "CANCELLED",
                null, null, false, false, null, "Download cancelado pelo usuário; temporário limpo.");
        }
        catch (Exception ex)
        {
            TryDeleteSafe(tempPath);
            return new UpdateStageResult(false, ActionLifecycleState.Failed, "STAGE_FAILED",
                null, null, false, false, null, $"Falha controlada no staging da atualização: {ex.Message}");
        }
    }

    /// <summary>
    /// C-01 &amp; M-04 hardened native Authenticode verification:
    /// - Enforces WTD_REVOKE_WHOLECHAIN + WTD_REVOCATION_CHECK_CHAIN.
    /// - Extracts verified signer X.509 certificate directly from WVT state data BEFORE WTD_STATEACTION_CLOSE (zero TOCTOU).
    /// - Matches exact Distinguished Name RDN (CN=/O=) or SHA-256 thumbprint fail-closed (never accepts null/empty policy).
    /// - Calls Marshal.DestroyStructure before FreeHGlobal to avoid leaking unmanaged Unicode strings.
    /// </summary>
    public static (bool AuthenticodeValid, bool PublisherMatched, string Detail) VerifyAuthenticodeAndPublisher(
        string filePath,
        string expectedPublisherPolicy)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return (false, false, "Arquivo não encontrado para verificação Authenticode.");
        }

        if (string.IsNullOrWhiteSpace(expectedPublisherPolicy))
        {
            return (false, false, "Política de publicador obrigatória está vazia (fail-closed).");
        }

        nint fileInfoPtr = nint.Zero;
        bool structured = false;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePath,
                hFile = nint.Zero,
                pgKnownSubject = nint.Zero
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            structured = true;

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = fileInfoPtr,
                dwStateAction = WTD_STATEACTION_VERIFY,
                dwProvFlags = WTD_REVOCATION_CHECK_CHAIN
            };

            Guid action = WintrustActionGenericVerifyV2;
            int hr = WinVerifyTrust(nint.Zero, ref action, ref data);

            bool pubMatched = false;
            string detail;
            try
            {
                if (hr != 0)
                {
                    detail = $"WinVerifyTrust retornou 0x{hr:X8} (não assinado, revogado ou cadeia não confiável).";
                }
                else
                {
                    using var signerCert = ExtractSignerCertificateFromWvtState(data.hWVTStateData);
                    if (signerCert is null)
                    {
                        detail = "Não foi possível extrair o certificado do assinante a partir do estado WinVerifyTrust.";
                    }
                    else
                    {
                        pubMatched = MatchesExpectedPublisherExact(signerCert, expectedPublisherPolicy);
                        detail = pubMatched
                            ? $"Assinatura Authenticode e publicador verificados ({signerCert.Subject})."
                            : $"Assinatura válida mas publicador '{signerCert.Subject}' diverge da política '{expectedPublisherPolicy}'.";
                    }
                }
            }
            finally
            {
                data.dwStateAction = WTD_STATEACTION_CLOSE;
                _ = WinVerifyTrust(nint.Zero, ref action, ref data);
            }

            return (hr == 0, pubMatched, detail);
        }
        finally
        {
            if (fileInfoPtr != nint.Zero)
            {
                if (structured) Marshal.DestroyStructure<WINTRUST_FILE_INFO>(fileInfoPtr);
                Marshal.FreeHGlobal(fileInfoPtr);
            }
        }
    }

    private static X509Certificate2? ExtractSignerCertificateFromWvtState(nint hWvtStateData)
    {
        if (hWvtStateData == nint.Zero) return null;
        nint provData = WTHelperProvDataFromStateData(hWvtStateData);
        if (provData == nint.Zero) return null;
        nint signerPtr = WTHelperGetProvSignerFromChain(provData, 0, fCounterSigner: false, 0);
        if (signerPtr == nint.Zero) return null;

        var signer = Marshal.PtrToStructure<CRYPT_PROVIDER_SGNR_PARTIAL>(signerPtr);
        if (signer.csCertChain == 0 || signer.pasCertChain == nint.Zero) return null;

        var leafCertStruct = Marshal.PtrToStructure<CRYPT_PROVIDER_CERT_PARTIAL>(signer.pasCertChain);
        if (leafCertStruct.pCert == nint.Zero) return null;

        // X509Certificate2(IntPtr) duplicates the CERT_CONTEXT so it outlives WTD_STATEACTION_CLOSE safely
        return new X509Certificate2(leafCertStruct.pCert);
    }

    private static bool MatchesExpectedPublisherExact(X509Certificate2 cert, string expectedPolicy)
    {
        string expected = expectedPolicy.Trim();
        // Option 1: pinned SHA-256 thumbprint (64 hex chars)
        if (Ignite40Contracts.IsValidLowerHexSha256(expected.ToLowerInvariant()))
        {
            string actualSha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);
            return string.Equals(actualSha256, expected, StringComparison.OrdinalIgnoreCase);
        }

        // Option 2: exact RDN segment match (e.g. "CN=IGNITE Project" or "O=IGNITE Project") — never loose substring!
        var rdns = cert.SubjectName.EnumerateRelativeDistinguishedNames();
        foreach (var rdn in rdns)
        {
            string typeName = rdn.GetSingleElementType().FriendlyName ?? "";
            string val = rdn.GetSingleElementValue() ?? "";
            string formatted = $"{typeName}={val}";
            if (string.Equals(formatted, expected, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private UpdateGateDecision EvaluateManifestWithOptionalLoopbackTest(
        UpdateManifestV1 manifest, DateTimeOffset nowUtc, UpdateVerificationEvidence evidence)
    {
        if (_allowLoopbackHttpForTesting && Uri.TryCreate(manifest.AssetUrl, UriKind.Absolute, out var rawUri) &&
            string.IsNullOrEmpty(rawUri.UserInfo) &&
            string.Equals(rawUri.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(rawUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(rawUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
        {
            var evalPolicy = _policy with
            {
                AllowedHosts = new HashSet<string>(_policy.AllowedHosts, StringComparer.OrdinalIgnoreCase) { "127.0.0.1", "localhost" }
            };
            var httpsMirror = manifest with { AssetUrl = $"https://{rawUri.Host}{rawUri.PathAndQuery}" };
            return Ignite40Contracts.EvaluateUpdateManifest(httpsMirror, _currentBuild, nowUtc, evidence, evalPolicy);
        }

        return Ignite40Contracts.EvaluateUpdateManifest(manifest, _currentBuild, nowUtc, evidence, _policy);
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        if (content.Headers.ContentLength is long cl && cl > maxBytes) return null;
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        byte[] buf = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    private async Task<HttpResponseMessage> SendValidatedGetAsync(Uri uri, CancellationToken ct)
    {
        Uri current = uri;
        for (int hops = 0; hops < 4; hops++)
        {
            var resp = await _http.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode is >= 300 and <= 399 && resp.Headers.Location is not null)
            {
                Uri next = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location
                    : new Uri(current, resp.Headers.Location);
                resp.Dispose();
                if (!IsAllowedUri(next.ToString(), out var validatedNext))
                {
                    throw new InvalidOperationException($"Redirecionamento bloqueado para origem fora da allowlist: {next.Host}");
                }
                current = validatedNext!;
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Excesso de redirecionamentos HTTP bloqueado.");
    }

    private bool IsAllowedUri(string rawUrl, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var parsed)) return false;
        if (!string.IsNullOrEmpty(parsed.UserInfo)) return false;

        if (_allowLoopbackHttpForTesting &&
            string.Equals(parsed.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(parsed.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase)))
        {
            uri = parsed;
            return true;
        }

        if (!string.Equals(parsed.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        if (parsed.Port != 443 && !parsed.IsDefaultPort) return false;
        if (!_policy.AllowedHosts.Contains(parsed.Host)) return false;

        uri = parsed;
        return true;
    }

    private static UpdateManifestV1? ParseStrictManifest(byte[] bytes)
    {
        using var doc = JsonDocument.Parse(bytes);
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return null;

        // M-03 fix: reject any truthy / non-False example_only (matches Python truthiness in contracts_v4.py)
        bool exampleOnly = false;
        if (r.TryGetProperty("example_only", out var ex))
        {
            if (ex.ValueKind != JsonValueKind.False) exampleOnly = true;
        }

        return new UpdateManifestV1(
            Schema: r.GetProperty("schema").GetInt32(),
            Version: r.GetProperty("version").GetString() ?? "",
            Sequence: r.GetProperty("sequence").GetInt32(),
            Channel: r.GetProperty("channel").GetString() ?? "",
            Rid: r.GetProperty("rid").GetString() ?? "",
            MinOsBuild: r.GetProperty("min_os_build").GetInt32(),
            IssuedUtc: r.GetProperty("issued_utc").GetString() ?? "",
            ExpiresUtc: r.GetProperty("expires_utc").GetString() ?? "",
            AssetName: r.GetProperty("asset_name").GetString() ?? "",
            AssetUrl: r.GetProperty("asset_url").GetString() ?? "",
            AssetSize: r.GetProperty("asset_size").GetInt64(),
            AssetSha256: r.GetProperty("asset_sha256").GetString() ?? "",
            PublisherPolicy: r.GetProperty("publisher_policy").GetString() ?? "",
            ExampleOnly: exampleOnly,
            ReleaseNotes: r.TryGetProperty("release_notes", out var rn) ? rn.GetString() : null);
    }

    private static bool HasReparsePointInPathOrAncestors(string path)
    {
        string full = Path.GetFullPath(path);
        var dir = new DirectoryInfo(full);
        while (dir is not null)
        {
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            if (File.Exists(dir.FullName) && File.GetAttributes(dir.FullName).HasFlag(FileAttributes.ReparsePoint)) return true;
            dir = dir.Parent;
        }
        return false;
    }

    private static bool TryEnsureHardenedStagingDirectory(string path, out string error)
    {
        error = string.Empty;
        try
        {
            Directory.CreateDirectory(path);
            if (HasReparsePointInPathOrAncestors(path))
            {
                error = "Reparse point detectado após criação do staging.";
                return false;
            }

            var dirInfo = new DirectoryInfo(path);
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var currentUser = WindowsIdentity.GetCurrent().User;
            if (currentUser is not null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    currentUser, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            }
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            security.AddAccessRule(new FileSystemAccessRule(
                admins, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            security.AddAccessRule(new FileSystemAccessRule(
                system, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            dirInfo.SetAccessControl(security);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void TryDeleteSafe(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
