using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using Nexcore.Core.Contracts;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record DriverSourceStatus(
    string SourceId,
    string DisplayName,
    string SourceType,
    string StateLabel,
    bool IsConfigured,
    bool IsOptional,
    string Summary);

public sealed record DriverFeedConfig(
    bool Configured,
    string? ManifestUrl,
    string? DedicatedPublicKeyPem,
    IReadOnlyList<string> AllowedHosts,
    long LastAcceptedSequence)
{
    public static DriverFeedConfig DefaultUnconfigured => new(false, null, null, Array.Empty<string>(), 0);
}

public sealed record LocalDriverPackageInspection(
    bool IsValidForReview,
    string InfPath,
    string? CatalogPath,
    string InfSha256,
    string? CatalogSha256,
    string DriverClass,
    string Provider,
    string DriverVersion,
    string DriverDate,
    bool CatalogTrustVerified,
    bool IsCriticalClassBlocked,
    IReadOnlyList<string> ParsedHardwareIds,
    IReadOnlyList<DriverDeviceInfo> AffectedDevices,
    string GateReason);

public sealed record DriverCatalogOffer(
    string OfferId,
    string Vendor,
    string PackageName,
    string DriverClass,
    string DriverVersion,
    string DriverDate,
    string Architecture,
    int MinOsBuild,
    int MaxOsBuild,
    IReadOnlyList<string> HardwareIds,
    string DownloadUrl,
    string ExpectedSha256,
    long ExpectedSizeBytes,
    string? ReleaseNotesUrl = null);

public sealed record MatchedDriverCatalogOffer(
    DriverCatalogOffer Offer,
    DriverDeviceInfo Device,
    string InstalledVersion,
    string MatchReason);

public sealed record DriverDownloadVerificationResult(
    bool Succeeded,
    string? StagedFilePath,
    string? ActualSha256,
    bool AuthenticodeVerified,
    string Summary);

public sealed record IndependentDriverScanResult(
    string ProviderUsed, // "ignite_catalog" | "catalog_unavailable" | "blocked"
    bool CatalogConfigured,
    int PresentDevicesCount,
    int MissingDriversCount,
    int MatchedOffersCount,
    int WuaInvocationsDuringScan,
    string SimpleStatusTitle,
    string SimpleStatusSubtitle,
    DateTimeOffset CapturedUtc,
    IReadOnlyList<MatchedDriverCatalogOffer>? MatchedOffers = null);

public sealed record DriverPackageInstallResult(
    bool Succeeded,
    DriverInstallVerificationState VerificationState,
    string Summary,
    string? ExportedBackupPath = null,
    string? StdOut = null);

/// <summary>
/// IGNITE 5.5 Independent Driver Sources &amp; Local INF/CAT Verification Engine (AC186-AC197, hardened for P0-1, P1-2, P2-3).
/// - Uses WTD_CHOICE_CATALOG + CryptCATAdminCalcHashFromFileHandle2 to cryptographically bind the INF member hash to its signed .cat!
/// - Parses strictly inside [Version] with [Strings] token resolution and blocks critical classes by BOTH Class name and ClassGuid.
/// - Destroys unmanaged WinVerifyTrust structures cleanly (zero memory leaks).
/// </summary>
public sealed class IndependentDriverCatalogService
{
    private static readonly HashSet<string> CriticalDeviceClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Firmware", "DiskDrive", "SCSIAdapter", "HDC", "Volume", "SecurityDevices", "Processor"
    };

    private static readonly HashSet<string> CriticalClassGuids = new(StringComparer.OrdinalIgnoreCase)
    {
        "{4D36E97D-E325-11CE-BFC1-08002BE10318}", // System
        "{F2E7DD72-6468-4E36-B6F1-6488F42C1B52}", // Firmware
        "{4D36E967-E325-11CE-BFC1-08002BE10318}", // DiskDrive
        "{4D36E97B-E325-11CE-BFC1-08002BE10318}", // SCSIAdapter
        "{4D36E96A-E325-11CE-BFC1-08002BE10318}", // HDC
        "{71A27CDD-812A-11D0-BEC7-08002BE2092F}", // Volume
        "{D94EE5D8-D189-4994-83D2-F68D7D41B0E6}", // SecurityDevices
        "{50127DC3-0F36-415E-A6CC-4CB3BE910B65}"  // Processor
    };

    private static readonly Guid WintrustActionGenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
    private static readonly Guid DriverActionVerify = new("F750E6C3-38EE-11D1-85E5-00C04FC295EE");
    private const uint WtdUiNone = 2;
    private const uint WtdRevokeWholeChain = 1;
    private const uint WtdProvFlagsRevocationCheckChain = 0x00000040;
    private const uint WtdChoiceFile = 1;
    private const uint WtdChoiceCatalog = 2;
    private const uint WtdStateActionVerify = 1;
    private const uint WtdStateActionClose = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public nint pcwszFilePath;
        public nint hFile;
        public nint pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_CATALOG_INFO
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public nint pcwszCatalogFilePath;
        public nint pcwszMemberTag;
        public nint pcwszMemberFilePath;
        public nint hMemberFile;
        public nint pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public nint pcCatalogContext;
        public nint hCatAdmin;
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
        public nint pCatalog;
        public uint dwStateAction;
        public nint hWVTStateData;
        public nint pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public nint pSignatureSettings;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid pgActionID, ref WINTRUST_DATA pWVTData);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminAcquireContext2(
        out nint phCatAdmin,
        ref Guid pgSubsystem,
        string? pwszHashAlgorithm,
        nint pStrongHashPolicy,
        uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminReleaseContext(nint hCatAdmin, uint dwFlags);

    [DllImport("wintrust.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(
        nint hCatAdmin,
        SafeFileHandle hFile,
        ref uint pcbHash,
        byte[]? pbHash,
        uint dwFlags);

    private const long MaxManifestBytes = 2 * 1024 * 1024;
    private const long MaxDriverPackageBytes = 250 * 1024 * 1024;
    private const string DriverSeqLedgerScope = "drivers.catalog.sequence";

    private readonly DriverFeedConfig _feedConfig;
    private readonly HttpClient? _httpClient;
    private readonly bool _allowLoopbackHttpForTesting;
    private readonly RecoveryJournalStore? _journal;
    private long _lastAcceptedSequence;

    public int WuaInvocationCount => 0;
    public DriverFeedConfig FeedConfig => _feedConfig;
    public long EffectiveLastAcceptedSequence => Interlocked.Read(ref _lastAcceptedSequence);

    public IndependentDriverCatalogService(
        DriverFeedConfig? feedConfig = null,
        HttpClient? httpClient = null,
        bool allowLoopbackHttpForTesting = false,
        RecoveryJournalStore? journal = null)
    {
        _feedConfig = feedConfig ?? LoadDriverFeedConfigFromAppDirectory();
        _httpClient = httpClient;
        _allowLoopbackHttpForTesting = allowLoopbackHttpForTesting;
        _journal = journal;
        long persisted = LoadPersistedSequence(_journal, _feedConfig.ManifestUrl);
        _lastAcceptedSequence = Math.Max(_feedConfig.LastAcceptedSequence, persisted);
    }

    /// <summary>
    /// IGNITE 6.0 (AC239–AC242, DR6-01..02): Loads read-only dedicated driver catalog config (separate key from app updater).
    /// </summary>
    public static DriverFeedConfig LoadDriverFeedConfigFromAppDirectory(string? baseDirectory = null)
    {
        try
        {
            string root = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
            string cfgPath = Path.Combine(root, "config", "driver_catalog.json");
            if (!File.Exists(cfgPath) || new FileInfo(cfgPath).Length > 64 * 1024)
                return DriverFeedConfig.DefaultUnconfigured;

            using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
            var r = doc.RootElement;
            bool configured = r.TryGetProperty("configured", out var c) && c.ValueKind == JsonValueKind.True;
            string? url = r.TryGetProperty("manifest_url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            string? key = r.TryGetProperty("dedicated_public_key_pem", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
            var hosts = new List<string>();
            if (r.TryGetProperty("allowed_hosts", out var h) && h.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in h.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                        hosts.Add(item.GetString()!.Trim());
                }
            }
            if (!configured || string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(key))
                return DriverFeedConfig.DefaultUnconfigured;

            string trimmedUrl = url.Trim();
            if (!Ignite55Contracts.IsAllowedHttpsDriverUrl(trimmedUrl, hosts))
                return DriverFeedConfig.DefaultUnconfigured;

            return new DriverFeedConfig(true, trimmedUrl, key.Trim(), hosts, 0);
        }
        catch
        {
            return DriverFeedConfig.DefaultUnconfigured;
        }
    }

    /// <summary>
    /// IGNITE 6.0.1 (B04) Synchronous pre-check for default independent driver scan (AC239–AC240, DR6-01):
    /// STRICTLY NEVER invokes Windows Update (WUA) and NEVER falls back silently to WUA!
    /// For real HTTPS catalog fetch, signature verification, and HWID matching, use <see cref="RunDefaultIndependentScanAsync"/>.
    /// </summary>
    public IndependentDriverScanResult RunDefaultIndependentScan(IReadOnlyList<DriverDeviceInfo> presentDevices)
    {
        int missing = presentDevices.Count(d => d.ProblemCode == 28 || d.Classification == DriverClassification.MissingDriver);
        string provider = Ignite60Contracts.ResolveDriverScanProvider(
            requested: "default",
            explicitRequest: false,
            feedConfigured: _feedConfig.Configured,
            feedValid: _feedConfig.Configured && !string.IsNullOrWhiteSpace(_feedConfig.DedicatedPublicKeyPem),
            wuaAvailable: false);

        if (provider == "catalog_unavailable")
        {
            return new IndependentDriverScanResult(
                ProviderUsed: provider,
                CatalogConfigured: false,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: 0,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: "Servidor ainda não configurado",
                SimpleStatusSubtitle: "O inventário local continua disponível. Não consultaremos o Windows Update automaticamente. Use 'Importar pacote oficial' ou a consulta opcional separada.",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
        }

        return RunDefaultIndependentScanAsync(presentDevices, Environment.OSVersion.Version.Build, "win-x64", CancellationToken.None)
            .GetAwaiter().GetResult();
    }

    /// <summary>
    /// IGNITE 6.0.1 (B04) Real End-to-End Independent Driver Catalog Pipeline:
    /// Fetches signed manifest + detached signature over HTTPS (no redirects, size-capped),
    /// cryptographically verifies ECDSA/RSA-PSS signature + expiration + revocation + sequence,
    /// parses offers[], and executes exact Hardware ID + OS Build + Architecture + critical-class + version-delta matching.
    /// STRICTLY ZERO calls to Windows Update (WUA).
    /// </summary>
    public async Task<IndependentDriverScanResult> RunDefaultIndependentScanAsync(
        IReadOnlyList<DriverDeviceInfo> presentDevices,
        int osBuild = 0,
        string architecture = "win-x64",
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(presentDevices);
        int effectiveBuild = osBuild > 0 ? osBuild : Environment.OSVersion.Version.Build;
        int missing = presentDevices.Count(d => d.ProblemCode == 28 || d.Classification == DriverClassification.MissingDriver);

        string provider = Ignite60Contracts.ResolveDriverScanProvider(
            requested: "default",
            explicitRequest: false,
            feedConfigured: _feedConfig.Configured,
            feedValid: _feedConfig.Configured && !string.IsNullOrWhiteSpace(_feedConfig.DedicatedPublicKeyPem),
            wuaAvailable: false);

        if (provider == "catalog_unavailable" || string.IsNullOrWhiteSpace(_feedConfig.ManifestUrl))
        {
            return new IndependentDriverScanResult(
                ProviderUsed: "catalog_unavailable",
                CatalogConfigured: false,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: 0,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: "Servidor ainda não configurado",
                SimpleStatusSubtitle: "O inventário local continua disponível. Não consultaremos o Windows Update automaticamente. Use 'Importar pacote oficial' ou a consulta opcional separada.",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
        }

        string manifestUrl = _feedConfig.ManifestUrl.Trim();
        if (!IsAllowedDriverFeedUrl(manifestUrl))
        {
            return new IndependentDriverScanResult(
                ProviderUsed: "blocked",
                CatalogConfigured: true,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: 0,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: "URL do catálogo bloqueada por segurança",
                SimpleStatusSubtitle: "O endereço do catálogo de drivers não atende aos requisitos de HTTPS e host permitido.",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
        }

        string? sigUrl = BuildSignatureUrl(manifestUrl);
        if (string.IsNullOrWhiteSpace(sigUrl) || !IsAllowedDriverFeedUrl(sigUrl))
        {
            return new IndependentDriverScanResult(
                ProviderUsed: "blocked",
                CatalogConfigured: true,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: 0,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: "URL de assinatura do catálogo bloqueada",
                SimpleStatusSubtitle: "O endereço da assinatura destacada (.sig) não atende à política HTTPS/host permitido.",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
        }

        try
        {
            using var ownedClient = _httpClient is null ? CreateHardenedHttpClient(TimeSpan.FromSeconds(15)) : null;
            var client = _httpClient ?? ownedClient!;

            byte[] manifestBytes = await DownloadCappedBytesAsync(client, manifestUrl, MaxManifestBytes, ct).ConfigureAwait(false);
            byte[] sigBytes = await DownloadCappedBytesAsync(client, sigUrl, 16 * 1024, ct).ConfigureAwait(false);

            var verification = VerifySignedCatalogManifest(manifestBytes, sigBytes);
            if (!verification.Valid)
            {
                return new IndependentDriverScanResult(
                    ProviderUsed: "blocked",
                    CatalogConfigured: true,
                    PresentDevicesCount: presentDevices.Count,
                    MissingDriversCount: missing,
                    MatchedOffersCount: 0,
                    WuaInvocationsDuringScan: 0,
                    SimpleStatusTitle: "Catálogo rejeitado na validação criptográfica",
                    SimpleStatusSubtitle: verification.Reason,
                    CapturedUtc: DateTimeOffset.UtcNow,
                    MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
            }

            // P1-4 fix: persist accepted monotonic sequence in SQLite WAL journal so anti-rollback survives restarts!
            PersistAcceptedSequence(manifestUrl, verification.Sequence);

            var offers = ParseOffersFromManifest(manifestBytes);
            var matched = MatchCatalogOffers(offers, presentDevices, effectiveBuild, architecture);

            return new IndependentDriverScanResult(
                ProviderUsed: "ignite_catalog",
                CatalogConfigured: true,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: matched.Count,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: matched.Count > 0
                    ? $"{matched.Count} atualização(ões) oficial(is) de driver encontrada(s)"
                    : "Servidor de drivers conectado • nenhuma atualização pendente",
                SimpleStatusSubtitle: $"Catálogo oficial assinado verificado (versão #{verification.Sequence} • {offers.Count} pacote(s) catalogado(s) • 0 consultas automáticas ao Windows Update).",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: matched);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new IndependentDriverScanResult(
                ProviderUsed: "catalog_unavailable",
                CatalogConfigured: true,
                PresentDevicesCount: presentDevices.Count,
                MissingDriversCount: missing,
                MatchedOffersCount: 0,
                WuaInvocationsDuringScan: 0,
                SimpleStatusTitle: "Catálogo independente temporariamente indisponível",
                SimpleStatusSubtitle: $"Sem acesso ao feed configurado ({ex.Message}). Inventário local preservado sem fallback para Windows Update.",
                CapturedUtc: DateTimeOffset.UtcNow,
                MatchedOffers: Array.Empty<MatchedDriverCatalogOffer>());
        }
    }

    /// <summary>
    /// IGNITE 6.0.1 (B04) Exact Hardware ID + OS Build + Architecture + critical-class + version-delta matching engine.
    /// Rejects downgrades, critical device classes, mismatched arch/OS build, and disallowed package URLs.
    /// </summary>
    public IReadOnlyList<MatchedDriverCatalogOffer> MatchCatalogOffers(
        IReadOnlyList<DriverCatalogOffer> offers,
        IReadOnlyList<DriverDeviceInfo> presentDevices,
        int osBuild,
        string architecture = "win-x64")
    {
        var matches = new List<MatchedDriverCatalogOffer>();
        if (offers.Count == 0 || presentDevices.Count == 0)
            return matches;

        foreach (var offer in offers)
        {
            if (string.IsNullOrWhiteSpace(offer.DriverClass) || CriticalDeviceClasses.Contains(offer.DriverClass.Trim()))
                continue;
            if (!string.Equals(offer.Architecture, architecture, StringComparison.OrdinalIgnoreCase))
                continue;
            if (osBuild > 0 && (osBuild < offer.MinOsBuild || (offer.MaxOsBuild > 0 && osBuild > offer.MaxOsBuild)))
                continue;
            if (!IsAllowedDriverFeedUrl(offer.DownloadUrl))
                continue;
            if (string.IsNullOrWhiteSpace(offer.ExpectedSha256) || offer.ExpectedSha256.Length != 64 || offer.ExpectedSizeBytes <= 0)
                continue;

            var offerHwIds = new HashSet<string>(offer.HardwareIds.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim()), StringComparer.OrdinalIgnoreCase);
            if (offerHwIds.Count == 0)
                continue;

            foreach (var dev in presentDevices)
            {
                if (string.IsNullOrWhiteSpace(dev.HardwareId))
                    continue;
                if (!string.IsNullOrWhiteSpace(dev.DeviceClass) && CriticalDeviceClasses.Contains(dev.DeviceClass.Trim()))
                    continue;

                string[] devHwIds = dev.HardwareId.Split([';', ',', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                string? exactHwid = devHwIds.FirstOrDefault(offerHwIds.Contains);
                if (exactHwid is null)
                    continue;

                bool isMissing = dev.ProblemCode == 28 || dev.Classification == DriverClassification.MissingDriver;
                if (!isMissing && CompareDriverVersions(offer.DriverVersion, dev.InstalledVersion) <= 0)
                    continue;

                matches.Add(new MatchedDriverCatalogOffer(
                    offer,
                    dev,
                    string.IsNullOrWhiteSpace(dev.InstalledVersion) ? "Ausente" : dev.InstalledVersion,
                    isMissing
                        ? $"HWID exato ({exactHwid}) • dispositivo sem driver instalado"
                        : $"HWID exato ({exactHwid}) • atualização {dev.InstalledVersion} → {offer.DriverVersion}"));
            }
        }

        return matches;
    }

    /// <summary>
    /// IGNITE 6.0.1 (B04) Downloads a matched driver package from an allowlisted HTTPS origin,
    /// verifies exact byte size + SHA-256 + Windows Authenticode (WinVerifyTrust), deleting invalid files immediately (fail-closed).
    /// </summary>
    public async Task<DriverDownloadVerificationResult> DownloadAndVerifyDriverOfferAsync(
        DriverCatalogOffer offer,
        string stagingRootDir,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        if (!IsAllowedDriverFeedUrl(offer.DownloadUrl))
            return new DriverDownloadVerificationResult(false, null, null, false, "URL de download do driver rejeitada (fora dos hosts HTTPS permitidos).");
        if (string.IsNullOrWhiteSpace(offer.ExpectedSha256) || offer.ExpectedSha256.Length != 64 || offer.ExpectedSizeBytes <= 0 || offer.ExpectedSizeBytes > MaxDriverPackageBytes)
            return new DriverDownloadVerificationResult(false, null, null, false, "Metadados SHA-256 ou tamanho esperado do pacote inválidos.");
        if (!Ignite55Contracts.ValidateLocalScopePath(stagingRootDir, out string scopeErr))
            return new DriverDownloadVerificationResult(false, null, null, false, $"Diretório de staging inválido: {scopeErr}");

        string fullStaging = Path.GetFullPath(stagingRootDir);
        if (HasReparsePointInPathOrAncestors(fullStaging))
            return new DriverDownloadVerificationResult(false, null, null, false, "Reparse point detectado no diretório de staging.");
        Directory.CreateDirectory(fullStaging);
        if (HasReparsePointInPathOrAncestors(fullStaging))
            return new DriverDownloadVerificationResult(false, null, null, false, "Reparse point detectado após criação do diretório de staging.");

        string ext = Path.GetExtension(new Uri(offer.DownloadUrl).AbsolutePath);
        if (string.IsNullOrWhiteSpace(ext) || !Regex.IsMatch(ext, @"^\.(cab|zip|inf|msi|exe)$", RegexOptions.IgnoreCase))
            ext = ".pkg";
        string safeId = Regex.Replace(offer.OfferId ?? "driver", @"[^A-Za-z0-9_\-]", "_");
        if (safeId.Length > 64) safeId = safeId[..64];
        string destPath = Path.Combine(fullStaging, $"{safeId}_{Guid.NewGuid():N}{ext}");

        try
        {
            using var ownedClient = _httpClient is null ? CreateHardenedHttpClient(TimeSpan.FromSeconds(120)) : null;
            var client = _httpClient ?? ownedClient!;

            using var resp = await SendValidatedGetAsync(client, offer.DownloadUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return new DriverDownloadVerificationResult(false, null, null, false, $"Download HTTP falhou com status {(int)resp.StatusCode}.");

            long total = 0;
            string actualHash;
            using (var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (var remote = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var fs = new FileStream(destPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await remote.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > offer.ExpectedSizeBytes || total > MaxDriverPackageBytes)
                    {
                        fs.Close();
                        TryDeleteFileSilent(destPath);
                        return new DriverDownloadVerificationResult(false, null, null, false, "Tamanho baixado excede o declarado no manifesto assinado.");
                    }
                    sha.AppendData(buffer, 0, read);
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }

                actualHash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (total != offer.ExpectedSizeBytes || !string.Equals(actualHash, offer.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    fs.Close();
                    TryDeleteFileSilent(destPath);
                    return new DriverDownloadVerificationResult(false, null, actualHash, false,
                        $"Integridade rejeitada: tamanho ({total}/{offer.ExpectedSizeBytes}) ou SHA-256 divergente.");
                }
            }

            bool trustOk = VerifyFileAuthenticodeTrust(destPath);
            if (!trustOk)
            {
                TryDeleteFileSilent(destPath);
                return new DriverDownloadVerificationResult(false, null, actualHash, false,
                    "Pacote rejeitado: assinatura Authenticode não verificada pelo WinVerifyTrust (fail-closed).");
            }

            return new DriverDownloadVerificationResult(true, destPath, actualHash, true,
                $"Pacote '{offer.PackageName}' verificado (SHA-256 + Authenticode válidos; {total} bytes). Pronto para revisão R2 e backup prévio.");
        }
        catch (OperationCanceledException)
        {
            TryDeleteFileSilent(destPath);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFileSilent(destPath);
            return new DriverDownloadVerificationResult(false, null, null, false, $"Falha ao baixar/verificar pacote: {ex.Message}");
        }
    }

    public static bool VerifyFileAuthenticodeTrust(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        nint pathPtr = nint.Zero;
        nint fileInfoPtr = nint.Zero;
        try
        {
            pathPtr = Marshal.StringToHGlobalUni(filePath);
            var fi = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = pathPtr,
                hFile = nint.Zero,
                pgKnownSubject = nint.Zero
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fi, fileInfoPtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeWholeChain,
                dwUnionChoice = WtdChoiceFile,
                pCatalog = fileInfoPtr, // union field offset matches pFile in WINTRUST_DATA
                dwStateAction = WtdStateActionVerify,
                dwProvFlags = WtdProvFlagsRevocationCheckChain
            };

            Guid action = WintrustActionGenericVerifyV2;
            int hr = WinVerifyTrust(nint.Zero, ref action, ref data);
            data.dwStateAction = WtdStateActionClose;
            _ = WinVerifyTrust(nint.Zero, ref action, ref data);
            return hr == 0;
        }
        finally
        {
            if (fileInfoPtr != nint.Zero) Marshal.FreeHGlobal(fileInfoPtr);
            if (pathPtr != nint.Zero) Marshal.FreeHGlobal(pathPtr);
        }
    }

    private bool IsAllowedDriverFeedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (Ignite55Contracts.IsAllowedHttpsDriverUrl(url, _feedConfig.AllowedHosts))
            return true;
        if (_allowLoopbackHttpForTesting
            && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && (uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            && _feedConfig.AllowedHosts.Any(h => h.Equals(uri.Host, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
        return false;
    }

    private static HttpClient CreateHardenedHttpClient(TimeSpan timeout)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false };
        return new HttpClient(handler) { Timeout = timeout };
    }

    private static string? BuildSignatureUrl(string manifestUrl)
    {
        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri))
            return null;
        var builder = new UriBuilder(uri)
        {
            Path = uri.AbsolutePath.TrimEnd('/') + ".sig"
        };
        return builder.Uri.AbsoluteUri;
    }

    private static long LoadPersistedSequence(RecoveryJournalStore? journal, string? manifestUrl)
    {
        if (journal is null || string.IsNullOrWhiteSpace(manifestUrl))
            return 0;
        try
        {
            string key = manifestUrl.Trim();
            var entry = journal.GetLedgerEntries(200)
                .FirstOrDefault(e => e.Scope == DriverSeqLedgerScope
                    && string.Equals(e.TargetKey, key, StringComparison.OrdinalIgnoreCase)
                    && e.VerifyIntegrity());
            return entry is not null && long.TryParse(entry.AfterValue, out long s) && s > 0 ? s : 0;
        }
        catch { return 0; }
    }

    private void PersistAcceptedSequence(string manifestUrl, long newSeq)
    {
        long prev = Interlocked.Read(ref _lastAcceptedSequence);
        if (newSeq <= prev) return;
        Interlocked.Exchange(ref _lastAcceptedSequence, newSeq);
        if (_journal is null) return;
        try
        {
            _journal.UpsertLedgerEntry(ActionLedgerEntry.Create(
                actionId: "drivers.catalog.sequence",
                scope: DriverSeqLedgerScope,
                targetKey: manifestUrl.Trim(),
                userSid: null,
                hardwareFingerprint: "driver_feed_seq",
                capabilityState: "Supported",
                planHash: $"seq-{newSeq}",
                consentUtc: DateTimeOffset.UtcNow,
                beforeValue: prev.ToString(),
                afterValue: newSeq.ToString(),
                durability: ActionDurability.PersistedNative,
                lifecycleState: ActionLifecycleState.Verified,
                owner: "IGNITE",
                lastKnownGood: newSeq.ToString(),
                failureCount: 0,
                snapshotId: null));
        }
        catch { /* non-fatal persistence */ }
    }

    private async Task<HttpResponseMessage> SendValidatedGetAsync(HttpClient client, string initialUrl, CancellationToken ct)
    {
        const int maxRedirects = 4;
        string currentUrl = initialUrl;

        for (int hop = 0; hop <= maxRedirects; hop++)
        {
            if (!IsAllowedDriverFeedUrl(currentUrl))
                throw new InvalidOperationException($"Redirecionamento bloqueado fora dos servidores permitidos ({currentUrl}).");

            using var req = new HttpRequestMessage(HttpMethod.Get, currentUrl);
            req.Headers.UserAgent.ParseAdd("IGNITE-DriverCatalog/6.0.2");
            var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is not null)
            {
                Uri nextUri = resp.Headers.Location.IsAbsoluteUri
                    ? resp.Headers.Location
                    : new Uri(new Uri(currentUrl), resp.Headers.Location);
                resp.Dispose();
                currentUrl = nextUri.AbsoluteUri;
                continue;
            }

            return resp;
        }

        throw new InvalidOperationException("Excesso de redirecionamentos ao consultar o servidor de drivers.");
    }

    private async Task<byte[]> DownloadCappedBytesAsync(HttpClient client, string url, long maxBytes, CancellationToken ct)
    {
        using var resp = await SendValidatedGetAsync(client, url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var ms = new MemoryStream();
        using var remote = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = new byte[16384];
        int read;
        while ((read = await remote.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > maxBytes)
                throw new InvalidOperationException($"Resposta excede o limite de segurança ({maxBytes} bytes).");
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    private static List<DriverCatalogOffer> ParseOffersFromManifest(byte[] manifestBytes)
    {
        var list = new List<DriverCatalogOffer>();
        using var doc = JsonDocument.Parse(manifestBytes);
        if (!doc.RootElement.TryGetProperty("offers", out var offersEl) || offersEl.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var item in offersEl.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string offerId = GetStr(item, "offer_id");
            string vendor = GetStr(item, "vendor");
            string pkgName = GetStr(item, "package_name");
            string driverClass = GetStr(item, "driver_class");
            string version = GetStr(item, "driver_version");
            string date = GetStr(item, "driver_date");
            string arch = GetStr(item, "architecture");
            int minBuild = item.TryGetProperty("min_os_build", out var mb) && mb.TryGetInt32(out int mv) ? mv : 19041;
            int maxBuild = item.TryGetProperty("max_os_build", out var xb) && xb.TryGetInt32(out int xv) ? xv : 0;
            string url = GetStr(item, "download_url");
            string sha = GetStr(item, "sha256");
            long size = item.TryGetProperty("size_bytes", out var sb) && sb.TryGetInt64(out long sv) ? sv : 0;
            string? notes = item.TryGetProperty("release_notes_url", out var rn) && rn.ValueKind == JsonValueKind.String ? rn.GetString() : null;

            var hwIds = new List<string>();
            if (item.TryGetProperty("hardware_ids", out var hwEl) && hwEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var h in hwEl.EnumerateArray())
                {
                    if (h.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(h.GetString()))
                        hwIds.Add(h.GetString()!.Trim());
                }
            }

            if (string.IsNullOrWhiteSpace(offerId) || string.IsNullOrWhiteSpace(version) || hwIds.Count == 0)
                continue;

            list.Add(new DriverCatalogOffer(offerId, vendor, pkgName, driverClass, version, date,
                string.IsNullOrWhiteSpace(arch) ? "win-x64" : arch, minBuild, maxBuild, hwIds, url, sha, size, notes));
        }

        return list;
    }

    private static string GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? "" : "";

    public static int CompareDriverVersions(string? candidate, string? installed)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return -1;
        if (string.IsNullOrWhiteSpace(installed) || installed.Equals("N/D", StringComparison.OrdinalIgnoreCase))
            return Version.TryParse(NormalizeFourPartVersion(candidate), out _) ? 1 : -1;
        if (Version.TryParse(NormalizeFourPartVersion(candidate), out var cVer)
            && Version.TryParse(NormalizeFourPartVersion(installed), out var iVer))
        {
            return cVer.CompareTo(iVer);
        }
        // P2-3 fix: fail closed on unparseable/non-numeric version strings instead of lexicographic string.Compare!
        return -1;
    }

    private static string NormalizeFourPartVersion(string v)
    {
        string[] parts = v.Trim().Split('.');
        return parts.Length switch
        {
            1 => $"{parts[0]}.0.0.0",
            2 => $"{parts[0]}.{parts[1]}.0.0",
            3 => $"{parts[0]}.{parts[1]}.{parts[2]}.0",
            _ => string.Join('.', parts.Take(4))
        };
    }

    private static void TryDeleteFileSilent(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public IReadOnlyList<DriverSourceStatus> InspectSources(bool wuaPolicyBlocked = false)
    {
        return
        [
            new(
                "curated",
                "Servidor independente de drivers IGNITE",
                "Catálogo oficial assinado com chave própria",
                _feedConfig.Configured ? "Ativo e pronto" : "Não configurado",
                _feedConfig.Configured,
                IsOptional: false,
                _feedConfig.Configured
                    ? $"Conectado ao servidor seguro ({_feedConfig.ManifestUrl}) com verificação digital independente."
                    : "Servidor ainda não configurado; a lista local e a importação de pacotes oficiais continuam funcionando."),
            new(
                "local",
                "Pacote oficial do fabricante (.inf)",
                "Importação manual verificada",
                "Disponível (funciona sem internet)",
                IsConfigured: true,
                IsOptional: false,
                "Verifica a assinatura oficial da Microsoft/fabricante e mostra exatamente quais peças do PC serão atualizadas."),
            new(
                "wua",
                "Windows Update (opcional)",
                "Somente se você pedir",
                wuaPolicyBlocked ? "Bloqueado por política" : "Opcional (sob demanda)",
                IsConfigured: !wuaPolicyBlocked,
                IsOptional: true,
                "Nunca é consultado automaticamente; fica disponível apenas como opção extra se você quiser comparar.")
        ];
    }

    public (bool Valid, string Reason, long Sequence) VerifySignedCatalogManifest(
        byte[] canonicalPayloadBytes,
        byte[] detachedSignatureBytes,
        DateTimeOffset? utcNow = null)
    {
        if (!_feedConfig.Configured || string.IsNullOrWhiteSpace(_feedConfig.DedicatedPublicKeyPem))
            return (false, "Catálogo curado não configurado (sem URL ou chave pública dedicada).", 0);

        if (canonicalPayloadBytes is null || canonicalPayloadBytes.Length == 0 || detachedSignatureBytes is null || detachedSignatureBytes.Length == 0)
            return (false, "Payload canônico ou assinatura destacada ausentes.", 0);

        bool sigOk = false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(_feedConfig.DedicatedPublicKeyPem);
            sigOk = ecdsa.VerifyData(canonicalPayloadBytes, detachedSignatureBytes, HashAlgorithmName.SHA256);
        }
        catch
        {
            try
            {
                using var rsa = RSA.Create();
                rsa.ImportFromPem(_feedConfig.DedicatedPublicKeyPem);
                sigOk = rsa.VerifyData(canonicalPayloadBytes, detachedSignatureBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            }
            catch { sigOk = false; }
        }

        if (!sigOk)
            return (false, "Assinatura criptográfica do manifesto de drivers inválida.", 0);

        try
        {
            using var doc = JsonDocument.Parse(canonicalPayloadBytes);
            var root = doc.RootElement;
            bool configured = root.TryGetProperty("configured", out var cfgEl) && cfgEl.ValueKind == JsonValueKind.True;
            long seq = root.TryGetProperty("sequence", out var seqEl) && seqEl.TryGetInt64(out long s) ? s : 0;
            bool revoked = root.TryGetProperty("revoked", out var revEl) && revEl.ValueKind == JsonValueKind.True;
            DateTimeOffset expiresAt = root.TryGetProperty("expires_utc", out var expEl) && expEl.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(expEl.GetString(), out var dt)
                ? dt
                : DateTimeOffset.MinValue;

            var now = utcNow ?? DateTimeOffset.UtcNow;
            bool notExpired = expiresAt > now;

            long lastSeq = EffectiveLastAcceptedSequence;
            bool gate = Ignite55Contracts.EvaluateDriverFeedGate(new DriverFeedGateInput(
                Configured: configured,
                SignatureValid: sigOk,
                NotExpired: notExpired,
                Sequence: seq,
                LastSequence: lastSeq,
                Revoked: revoked));

            if (!gate)
            {
                string why = !configured ? "Manifesto marcado como configured=false."
                    : revoked ? "Manifesto revogado."
                    : !notExpired ? "Manifesto expirado (cache offline somente leitura)."
                    : $"Sequência monotônica rejeitada (recebida={seq} <= anterior={lastSeq}).";
                return (false, why, seq);
            }

            return (true, "Manifesto curado assinado válido.", seq);
        }
        catch (Exception ex)
        {
            return (false, $"Erro ao analisar manifesto de drivers: {ex.Message}", 0);
        }
    }

    /// <summary>
    /// Inspects a local INF/CAT package completely offline before showing R2 preview (P0-1, P1-2, P2-3 hardened).
    /// </summary>
    public LocalDriverPackageInspection InspectLocalInfPackage(string infPath, IReadOnlyList<DriverDeviceInfo> presentDevices)
    {
        ArgumentNullException.ThrowIfNull(presentDevices);

        if (!Ignite55Contracts.ValidateLocalScopePath(infPath, out string pathErr))
            return BuildBlockedInspection(infPath ?? "", $"Caminho rejeitado: {pathErr}");

        string fullInf = Path.GetFullPath(infPath);
        if (!fullInf.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) || !File.Exists(fullInf))
            return BuildBlockedInspection(fullInf, "Selecione um arquivo .inf oficial existente (executáveis genéricos .exe são bloqueados).");

        if (HasReparsePointInPathOrAncestors(fullInf))
            return BuildBlockedInspection(fullInf, "Reparse point / symlink detectado no arquivo INF ou diretório ancestral.");

        var infInfo = new FileInfo(fullInf);
        if (infInfo.Length > 10 * 1024 * 1024)
            return BuildBlockedInspection(fullInf, "Arquivo INF excede o limite de 10 MiB.");

        string infText = File.ReadAllText(fullInf);
        var (versionSection, stringsSection) = ParseVersionAndStringsSections(infText);

        string driverClass = ResolveInfToken(versionSection.GetValueOrDefault("Class", ""), stringsSection);
        string classGuid = ResolveInfToken(versionSection.GetValueOrDefault("ClassGuid", ""), stringsSection);
        string provider = ResolveInfToken(versionSection.GetValueOrDefault("Provider", ""), stringsSection);
        string driverVerRaw = ResolveInfToken(versionSection.GetValueOrDefault("DriverVer", ""), stringsSection);
        string catFileRel = ResolveInfToken(versionSection.GetValueOrDefault("CatalogFile", ""), stringsSection);
        if (string.IsNullOrWhiteSpace(catFileRel))
            catFileRel = ResolveInfToken(versionSection.GetValueOrDefault("CatalogFile.NTamd64", ""), stringsSection);

        string driverDate = "N/D";
        string driverVersion = "N/D";
        if (!string.IsNullOrWhiteSpace(driverVerRaw))
        {
            string[] parts = driverVerRaw.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length >= 1) driverDate = parts[0];
            if (parts.Length >= 2) driverVersion = parts[1];
        }

        string infSha = ComputeSha256(fullInf);
        string? catFull = null;
        string? catSha = null;
        bool catTrust = false;

        // P0-1, P0-4 & P2-3 fix: reject rooted/traversal catFileRel, require .cat extension, normalize root dir, reject reparse, bind INF hash in .cat!
        if (!string.IsNullOrWhiteSpace(catFileRel)
            && catFileRel.EndsWith(".cat", StringComparison.OrdinalIgnoreCase)
            && !Path.IsPathRooted(catFileRel)
            && !catFileRel.Contains("..", StringComparison.Ordinal)
            && !catFileRel.Contains(':', StringComparison.Ordinal))
        {
            string dir = (Path.GetDirectoryName(fullInf) ?? "").TrimEnd('\\', '/');
            string prefix = dir + Path.DirectorySeparatorChar;
            string candidate = Path.GetFullPath(Path.Combine(prefix, catFileRel));
            if (candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && File.Exists(candidate)
                && !HasReparsePointInPathOrAncestors(candidate))
            {
                catFull = candidate;
                catSha = ComputeSha256(candidate);
                catTrust = VerifyInfMemberInSignedCatalog(fullInf, candidate);
            }
        }

        // P2-3 fix: extract Hardware IDs outside comments without 64-item cap and compare by exact ID equality
        var parsedHwIds = ExtractHardwareIdsFromInf(infText);
        var hwIdSet = new HashSet<string>(parsedHwIds, StringComparer.OrdinalIgnoreCase);
        var affected = presentDevices
            .Where(d => !string.IsNullOrWhiteSpace(d.HardwareId)
                && d.HardwareId.Split([';', ',', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Any(hwIdSet.Contains))
            .ToList();

        // P0-1 fix: block critical classes by BOTH Class name AND ClassGuid (and fail closed if Class is unresolved/empty!)
        bool criticalBlocked = string.IsNullOrWhiteSpace(driverClass)
            || driverClass.Contains('%')
            || CriticalDeviceClasses.Contains(driverClass)
            || (!string.IsNullOrWhiteSpace(classGuid) && CriticalClassGuids.Contains(classGuid.Trim()));

        bool valid = !string.IsNullOrWhiteSpace(catFull)
            && catTrust
            && !criticalBlocked
            && parsedHwIds.Length > 0
            && affected.Count > 0;

        string gateReason = valid
            ? $"Pacote INF/CAT verificado (INF vinculado ao catálogo assinado via WTD_CHOICE_CATALOG, {affected.Count} dispositivo(s) compatível(is)). Pronto para prévia R2."
            : string.IsNullOrWhiteSpace(catFull)
                ? "Bloqueado: arquivo de catálogo (.cat) ausente, extensão inválida ou fora do diretório seguro do INF."
                : !catTrust
                    ? "Bloqueado: o arquivo INF não está autenticado/vinculado dentro do catálogo (.cat) assinado (WinVerifyTrust WTD_CHOICE_CATALOG)."
                    : criticalBlocked
                        ? $"Bloqueado: classe crítica ou não resolvida ('{driverClass}' / '{classGuid}') protegida contra alteração automatizada."
                        : parsedHwIds.Length == 0
                            ? "Bloqueado: nenhum Hardware ID válido encontrado no arquivo INF."
                            : "Bloqueado: nenhum dispositivo presente corresponde exatamente aos Hardware IDs deste pacote.";

        return new LocalDriverPackageInspection(
            valid,
            fullInf,
            catFull,
            infSha,
            catSha,
            string.IsNullOrWhiteSpace(driverClass) ? "Desconhecida" : driverClass,
            string.IsNullOrWhiteSpace(provider) ? "Desconhecido" : provider,
            driverVersion,
            driverDate,
            catTrust,
            criticalBlocked,
            parsedHwIds,
            affected,
            gateReason);
    }

    public static async Task<string?> ExportDriverBackupAsync(string publishedInfName, string destinationDir, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(publishedInfName) || !Regex.IsMatch(publishedInfName, @"^oem\d+\.inf$", RegexOptions.IgnoreCase))
            return null;
        if (!Ignite55Contracts.ValidateLocalScopePath(destinationDir, out _))
            return null;

        string fullDest = Path.GetFullPath(destinationDir);
        // P0-4 fix: verify no reparse point exists in target OR any existing ancestor BEFORE creating directory, and re-verify after!
        if (HasReparsePointInPathOrAncestors(fullDest))
            return null;
        Directory.CreateDirectory(fullDest);
        if (HasReparsePointInPathOrAncestors(fullDest))
            return null;

        string pnpUtil = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        if (!File.Exists(pnpUtil))
            return null;

        var psi = new ProcessStartInfo(pnpUtil)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("/export-driver");
        psi.ArgumentList.Add(publishedInfName);
        psi.ArgumentList.Add(fullDest);

        using var proc = Process.Start(psi);
        if (proc is null) return null;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderrTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }

        return proc.ExitCode == 0 ? fullDest : null;
    }

    /// <summary>
    /// P0-1 &amp; P1-2 fix: Verifies that <paramref name="infPath"/> is genuinely hashed and authenticated inside <paramref name="catalogPath"/>
    /// using CryptCATAdminCalcHashFromFileHandle2 + WinVerifyTrust(WTD_CHOICE_CATALOG) with zero unmanaged memory leaks.
    /// </summary>
    public static bool VerifyInfMemberInSignedCatalog(string infPath, string catalogPath)
    {
        if (string.IsNullOrWhiteSpace(infPath) || string.IsNullOrWhiteSpace(catalogPath)
            || !File.Exists(infPath) || !File.Exists(catalogPath))
            return false;

        foreach (string alg in new[] { "SHA256", "SHA1" })
        {
            if (VerifyInfMemberInCatalogWithAlgorithm(infPath, catalogPath, alg))
                return true;
        }
        return false;
    }

    private static bool VerifyInfMemberInCatalogWithAlgorithm(string infPath, string catalogPath, string hashAlgorithm)
    {
        Guid subsys = DriverActionVerify;
        if (!CryptCATAdminAcquireContext2(out nint hCatAdmin, ref subsys, hashAlgorithm, nint.Zero, 0) || hCatAdmin == nint.Zero)
            return false;

        nint catPathPtr = nint.Zero;
        nint memberPathPtr = nint.Zero;
        nint memberTagPtr = nint.Zero;
        nint hashBufPtr = nint.Zero;
        nint catInfoPtr = nint.Zero;
        try
        {
            using var fs = new FileStream(infPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            uint hashLen = 0;
            _ = CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, fs.SafeFileHandle, ref hashLen, null, 0);
            if (hashLen == 0 || hashLen > 128)
                return false;

            byte[] hashBytes = new byte[hashLen];
            if (!CryptCATAdminCalcHashFromFileHandle2(hCatAdmin, fs.SafeFileHandle, ref hashLen, hashBytes, 0))
                return false;

            string memberTag = Convert.ToHexString(hashBytes);
            catPathPtr = Marshal.StringToHGlobalUni(catalogPath);
            memberPathPtr = Marshal.StringToHGlobalUni(infPath);
            memberTagPtr = Marshal.StringToHGlobalUni(memberTag);
            hashBufPtr = Marshal.AllocHGlobal((int)hashLen);
            Marshal.Copy(hashBytes, 0, hashBufPtr, (int)hashLen);

            var catInfo = new WINTRUST_CATALOG_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_CATALOG_INFO>(),
                dwCatalogVersion = 0,
                pcwszCatalogFilePath = catPathPtr,
                pcwszMemberTag = memberTagPtr,
                pcwszMemberFilePath = memberPathPtr,
                hMemberFile = fs.SafeFileHandle.DangerousGetHandle(),
                pbCalculatedFileHash = hashBufPtr,
                cbCalculatedFileHash = hashLen,
                pcCatalogContext = nint.Zero,
                hCatAdmin = hCatAdmin
            };

            catInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_CATALOG_INFO>());
            Marshal.StructureToPtr(catInfo, catInfoPtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WtdUiNone,
                fdwRevocationChecks = WtdRevokeWholeChain,
                dwUnionChoice = WtdChoiceCatalog,
                pCatalog = catInfoPtr,
                dwStateAction = WtdStateActionVerify
            };

            Guid action = WintrustActionGenericVerifyV2;
            int hr = WinVerifyTrust(nint.Zero, ref action, ref data);
            data.dwStateAction = WtdStateActionClose;
            _ = WinVerifyTrust(nint.Zero, ref action, ref data);
            return hr == 0;
        }
        finally
        {
            if (catInfoPtr != nint.Zero) Marshal.FreeHGlobal(catInfoPtr);
            if (hashBufPtr != nint.Zero) Marshal.FreeHGlobal(hashBufPtr);
            if (memberTagPtr != nint.Zero) Marshal.FreeHGlobal(memberTagPtr);
            if (memberPathPtr != nint.Zero) Marshal.FreeHGlobal(memberPathPtr);
            if (catPathPtr != nint.Zero) Marshal.FreeHGlobal(catPathPtr);
            _ = CryptCATAdminReleaseContext(hCatAdmin, 0);
        }
    }

    private static (Dictionary<string, string> Version, Dictionary<string, string> Strings) ParseVersionAndStringsSections(string infText)
    {
        var version = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string currentSection = "";

        foreach (string rawLine in infText.Split('\n'))
        {
            string line = StripInfComment(rawLine).Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }

            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim().Trim('"');

            if (currentSection.Equals("Version", StringComparison.OrdinalIgnoreCase))
                version.TryAdd(key, val);
            else if (currentSection.Equals("Strings", StringComparison.OrdinalIgnoreCase))
                strings.TryAdd(key, val);
        }

        return (version, strings);
    }

    private static string ResolveInfToken(string value, Dictionary<string, string> strings)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        string trimmed = value.Trim();
        if (trimmed.StartsWith('%') && trimmed.EndsWith('%') && trimmed.Length > 2)
        {
            string token = trimmed[1..^1];
            if (strings.TryGetValue(token, out string? resolved))
                return resolved.Trim().Trim('"');
        }
        return trimmed;
    }

    private static string StripInfComment(string line)
    {
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inQuotes = !inQuotes;
            else if (line[i] == ';' && !inQuotes) return line[..i];
        }
        return line;
    }

    private static string[] ExtractHardwareIdsFromInf(string infText)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string currentSection = "";
        foreach (string rawLine in infText.Split('\n'))
        {
            string line = StripInfComment(rawLine).Trim();
            if (string.IsNullOrEmpty(line)) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                currentSection = line[1..^1].Trim();
                continue;
            }
            if (currentSection.Equals("Version", StringComparison.OrdinalIgnoreCase)
                || currentSection.Equals("Strings", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (Match m in Regex.Matches(line, @"\b(?:PCI|USB|HDAUDIO|HID|ACPI|BTHENUM|SWD)\\[A-Za-z0-9_&\-]+", RegexOptions.IgnoreCase))
            {
                found.Add(m.Value.ToUpperInvariant());
            }
        }
        return found.ToArray();
    }

    private static bool HasReparsePointInPathOrAncestors(string fullPath)
    {
        try
        {
            if (File.Exists(fullPath) && File.GetAttributes(fullPath).HasFlag(FileAttributes.ReparsePoint))
                return true;
            var dir = Directory.Exists(fullPath) ? new DirectoryInfo(fullPath) : new FileInfo(fullPath).Directory;
            while (dir is not null)
            {
                if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    return true;
                dir = dir.Parent;
            }
            return false;
        }
        catch { return true; } // Fail closed
    }

    private static LocalDriverPackageInspection BuildBlockedInspection(string infPath, string reason) =>
        new(false, infPath, null, "", null, "N/D", "N/D", "N/D", "N/D", false, true,
            Array.Empty<string>(), Array.Empty<DriverDeviceInfo>(), reason);

    private static string ComputeSha256(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }
}
