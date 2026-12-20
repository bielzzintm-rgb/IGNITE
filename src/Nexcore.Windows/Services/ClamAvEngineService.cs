using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;

namespace Nexcore.Windows.Services;

public sealed record ClamAvCvdHeaderInfo(
    string FileName,
    string BuildTimeRaw,
    DateTimeOffset? BuildTimeUtc,
    int Version,
    long SignatureCount,
    int FunctionalityLevel,
    string Builder,
    long UnixTimestamp);

public sealed record ClamAvEngineStatus(
    SecurityEngineCapabilityState CapabilityState,
    bool BinaryPresent,
    string EngineRootDirectory,
    string DatabaseDirectory,
    string EngineVersion,
    bool PackageManifestVerified,
    bool LicenseApproved,
    bool DbValid,
    string DbVersionSummary,
    long TotalSignatures,
    DateTimeOffset? LastDbUpdateUtc,
    double DbAgeHours,
    bool QuarantineAllowedByEngine,
    string StatusLabel,
    string DiagnosticDetail);

public sealed record ClamAvDetectionFinding(
    string ScanId,
    string EngineName,
    string EngineVersion,
    string DbVersion,
    string FilePath,
    string DetectionName,
    string? FileSha256,
    long FileSizeBytes,
    DateTimeOffset DetectedUtc);

public sealed record ClamAvScanReport(
    string ScanId,
    string ProfileName,
    string ScopeDescription,
    SecurityScanOutcomeKind Outcome,
    string OutcomeLabelPtBr,
    int ExitCode,
    int ScannedFiles,
    int InfectedFiles,
    int ErrorCount,
    int SkippedCount,
    bool Completed,
    bool Truncated,
    bool Cancelled,
    bool StaleDbWarning,
    string EngineVersion,
    string DbVersion,
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    IReadOnlyList<ClamAvDetectionFinding> Findings,
    string Summary);

public sealed record OptionalComplementDescriptor(
    string Id,
    string Name,
    string Role,
    bool Installed,
    bool LicensedAndGated,
    bool CanAuthorizeQuarantine,
    string StatusLabel,
    string PolicyNote);

public sealed record ClamProcessResult(int ExitCode, string StdOut, string StdErr, bool TimedOut, bool Cancelled);

/// <summary>
/// Independent on-demand ClamAV security engine manager (F27; AC113-AC116, AC131, AC133-AC139, AC147, AC150-AC152).
/// HARDENED (C-03, H-01, H-03, L-02):
/// - Verifies engine_manifest.verified.json via Ignite51Contracts.EvaluateEnginePackageGate + pinned clamscan.exe SHA-256
///   + anti-reparse checks BEFORE reporting Ready or starting clamscan.exe (never trusts 0-byte marker files!).
/// - Preserves exact signed dbAgeHours (negative clock skew / future DB -> Blocked per contracts51.py!).
/// - Requires full 512-byte CVD headers with SignatureCount &gt; 0 and valid stime.
/// - Acquires MaintenanceQueueService global heavy lock during RunReadOnlyScanAsync.
/// - Strictly correlates infectedSummary == findings.Count, avoids stdout/stderr error double-counting, detects pt-BR/size-limit skips.
/// - Quotes DatabaseDirectory and rejects control/injection characters in GenerateSafeFreshClamConfig.
/// </summary>
public sealed class ClamAvEngineService
{
    private const int CvdHeaderLength = 512;
    private const long MaxSingleScanFileMb = 100;
    private const long MaxTotalScanSizeMb = 250;
    private const int MaxArchiveRecursion = 16;
    private const int MaxDirectoryRecursion = 20;

    private static readonly Regex InfectedLineRegex = new(
        @"\A(?<path>.+?):\s+(?<sig>[^\r\n]+?)\s+FOUND\s*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ScannedFilesRegex = new(
        @"\AScanned files:\s*(?<n>[0-9]+)\s*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex InfectedFilesRegex = new(
        @"\AInfected files:\s*(?<n>[0-9]+)\s*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex TotalErrorsRegex = new(
        @"\ATotal errors:\s*(?<n>[0-9]+)\s*\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly string _engineRootDir;
    private readonly string _databaseDir;
    private readonly MaintenanceQueueService? _queue;
    private readonly Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ClamProcessResult>> _processRunner;

    public ClamAvEngineService(
        string? engineRootDirectory = null,
        string? databaseDirectory = null,
        MaintenanceQueueService? queue = null,
        Func<ProcessStartInfo, TimeSpan, CancellationToken, Task<ClamProcessResult>>? processRunner = null)
    {
        string baseDir = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "engines", "clamav");
        _engineRootDir = string.IsNullOrWhiteSpace(engineRootDirectory) ? baseDir : engineRootDirectory;
        _databaseDir = string.IsNullOrWhiteSpace(databaseDirectory)
            ? Path.Combine(_engineRootDir, "db")
            : databaseDirectory;
        _queue = queue;
        _processRunner = processRunner ?? RunProcessBoundedAsync;
    }

    public string EngineRootDirectory => _engineRootDir;
    public string DatabaseDirectory => _databaseDir;

    /// <summary>
    /// Inspects local ClamAV engine &amp; CVD/CLD databases (C-03 hardened, completely independent of Defender).
    /// </summary>
    public ClamAvEngineStatus InspectEngineStatus(bool defenderActive = false, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        string clamscanPath = Path.Combine(_engineRootDir, "clamscan.exe");
        string manifestPath = Path.Combine(_engineRootDir, "engine_manifest.verified.json");
        string licensePath = Path.Combine(_engineRootDir, "COPYING.txt");

        bool noReparseEngine = !HasReparsePointInChain(_engineRootDir) && !HasReparsePointInChain(_databaseDir);
        bool binaryPresent = noReparseEngine && File.Exists(clamscanPath) && (File.GetAttributes(clamscanPath) & FileAttributes.ReparsePoint) == 0;
        bool licenseApproved = binaryPresent && File.Exists(licensePath) && new FileInfo(licensePath).Length > 100;

        // C-03 fix: verify real manifest schema + pinned SHA-256 digest of clamscan.exe + EvaluateEnginePackageGate!
        var (packageVerified, manifestVersion) = VerifyInstalledPackageManifest(manifestPath, clamscanPath, licenseApproved, noReparseEngine);

        var cvdHeaders = noReparseEngine ? ReadDatabaseHeaders(_databaseDir) : [];
        bool hasMain = cvdHeaders.Any(h => h.FileName.StartsWith("main.", StringComparison.OrdinalIgnoreCase));
        bool hasDaily = cvdHeaders.Any(h => h.FileName.StartsWith("daily.", StringComparison.OrdinalIgnoreCase));
        bool dbValid = cvdHeaders.Count > 0 && (hasMain || hasDaily);

        DateTimeOffset? newestDbTime = cvdHeaders
            .Where(h => h.BuildTimeUtc.HasValue)
            .Select(h => h.BuildTimeUtc!.Value)
            .OrderByDescending(t => t)
            .FirstOrDefault();
        if (newestDbTime == default) newestDbTime = null;

        // C-03 fix: NEVER clamp negative dbAgeHours to 0! Future-dated DB / rolled-back clock MUST fail closed -> Blocked.
        double dbAgeHours = dbValid && newestDbTime.HasValue
            ? (now - newestDbTime.Value).TotalHours
            : -1.0;

        long totalSigs = cvdHeaders.Sum(h => h.SignatureCount);
        string dbVersionSummary = dbValid
            ? string.Join(" | ", cvdHeaders.Select(h => $"{h.FileName} v{h.Version} ({h.SignatureCount:N0} sigs)"))
            : "Ausente / não instalada";

        var capState = Ignite51Contracts.EvaluateEngineCapability(new ClamAvEngineCapabilityInput(
            PackageVerified: packageVerified,
            LicenseApproved: licenseApproved,
            RidSupported: RuntimeInformation.ProcessArchitecture == Architecture.X64,
            SupportedVersion: binaryPresent && !string.IsNullOrWhiteSpace(manifestVersion),
            DbValid: dbValid,
            DbAgeHours: dbAgeHours,
            DefenderActive: defenderActive));

        string engineVersion = binaryPresent ? (manifestVersion ?? ReadFileVersionSafe(clamscanPath)) : "Não instalado";
        bool quarantineAllowed = capState == SecurityEngineCapabilityState.Ready;

        string statusLabel = capState switch
        {
            SecurityEngineCapabilityState.Ready => "Pronto (ClamAV independente)",
            SecurityEngineCapabilityState.Limited => "Limitado (base > 48h — somente leitura, quarentena bloqueada)",
            _ => !binaryPresent
                ? "Bloqueado — pacote oficial ClamAV aguardando instalação assinada (GPLv2)"
                : !packageVerified
                    ? "Bloqueado — manifesto assinado ou digest SHA-256 do binário não verificado"
                    : dbValid && dbAgeHours < 0
                        ? "Bloqueado — relógio inconsistente (base com data futura)"
                        : "Bloqueado — definições CVD ausentes ou inválidas"
        };

        string detail = capState switch
        {
            SecurityEngineCapabilityState.Ready =>
                $"ClamAV {engineVersion} pronto e independente do Windows Defender. Base atualizada há {dbAgeHours:F1}h ({totalSigs:N0} assinaturas).",
            SecurityEngineCapabilityState.Limited =>
                $"Base de assinaturas com {dbAgeHours:F1}h (> 48h). Varredura somente leitura liberada com aviso; quarentena bloqueada até atualizar via FreshClam.",
            _ =>
                "Para ativar o scanner independente ClamAV, instale o pacote oficial Cisco Talos com manifesto assinado, digest SHA-256 pinado verificado, licença GPLv2 e atualize a base FreshClam. Não depende do Windows Defender."
        };

        return new ClamAvEngineStatus(
            capState, binaryPresent, _engineRootDir, _databaseDir, engineVersion,
            packageVerified, licenseApproved, dbValid, dbVersionSummary, totalSigs,
            newestDbTime, dbAgeHours, quarantineAllowed, statusLabel, detail);
    }

    private static (bool Verified, string? Version) VerifyInstalledPackageManifest(
        string manifestPath,
        string clamscanPath,
        bool licenseApproved,
        bool secureStaging)
    {
        if (!secureStaging || !File.Exists(manifestPath) || !File.Exists(clamscanPath))
            return (false, null);

        try
        {
            if ((File.GetAttributes(manifestPath) & FileAttributes.ReparsePoint) != 0) return (false, null);
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
            var root = doc.RootElement;

            string? origin = root.TryGetProperty("official_origin", out var oProp) ? oProp.GetString() : null;
            string? shaPinned = root.TryGetProperty("clamscan_sha256", out var sProp) ? sProp.GetString() : null;
            string? version = root.TryGetProperty("version", out var vProp) ? vProp.GetString() : null;
            string? rid = root.TryGetProperty("rid", out var rProp) ? rProp.GetString() : null;
            string? sbom = root.TryGetProperty("sbom_id", out var sbProp) ? sbProp.GetString() : null;
            string? sigB64 = root.TryGetProperty("signature_base64", out var sigProp) ? sigProp.GetString() : null;
            string? pubKeyPem = root.TryGetProperty("pinned_public_key_pem", out var pkProp) ? pkProp.GetString() : null;
            string? signedPayload = root.TryGetProperty("signed_payload", out var spProp) ? spProp.GetString() : null;

            bool officialOrigin = !string.IsNullOrWhiteSpace(origin)
                && origin.StartsWith("https://github.com/Cisco-Talos/clamav", StringComparison.OrdinalIgnoreCase);

            bool supportedRid = string.Equals(rid, "win-x64", StringComparison.OrdinalIgnoreCase)
                && RuntimeInformation.ProcessArchitecture == Architecture.X64;

            bool supportedVersion = !string.IsNullOrWhiteSpace(version) && version.StartsWith("1.", StringComparison.Ordinal);

            bool pinnedDigestOk = false;
            if (!string.IsNullOrWhiteSpace(shaPinned) && shaPinned.Length == 64)
            {
                var (actualSha, _) = TryComputeFileHashSafe(clamscanPath);
                pinnedDigestOk = actualSha is not null && string.Equals(actualSha, shaPinned, StringComparison.OrdinalIgnoreCase);
            }

            bool signatureOk = !string.IsNullOrWhiteSpace(sigB64)
                && !string.IsNullOrWhiteSpace(pubKeyPem)
                && !string.IsNullOrWhiteSpace(signedPayload)
                && AppUpdaterService.VerifyDetachedSignature(Encoding.UTF8.GetBytes(signedPayload), sigB64, pubKeyPem);

            bool gateOk = Ignite51Contracts.EvaluateEnginePackageGate(new EnginePackageGateInput(
                VerifiedSignedManifest: signatureOk,
                OfficialOrigin: officialOrigin,
                PinnedDigest: pinnedDigestOk,
                SupportedVersion: supportedVersion,
                SupportedRid: supportedRid,
                LicenseApproval: licenseApproved,
                SbomRecorded: !string.IsNullOrWhiteSpace(sbom),
                SecureStaging: secureStaging));

            return (gateOk, supportedVersion ? version : null);
        }
        catch
        {
            return (false, null);
        }
    }

    /// <summary>
    /// Parses the official ClamAV 512-byte ASCII CVD/CLD database header directly from disk (C-03 hardened).
    /// Requires full 512 bytes, SignatureCount &gt; 0, and valid positive timestamp.
    /// </summary>
    public static ClamAvCvdHeaderInfo? ParseCvdHeader(byte[] headerBytes, string fileName)
    {
        if (headerBytes is null || headerBytes.Length < CvdHeaderLength) return null;
        string text = Encoding.ASCII.GetString(headerBytes, 0, CvdHeaderLength).TrimEnd('\0', ' ', '\r', '\n');
        if (!text.StartsWith("ClamAV-VDB:", StringComparison.Ordinal))
        {
            return null;
        }

        string[] parts = text.Split(':');
        if (parts.Length < 9) return null;

        string buildTimeRaw = parts[1].Trim();
        if (!int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int version) || version <= 0)
            return null;
        if (!long.TryParse(parts[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sigs) || sigs <= 0)
            return null;
        int.TryParse(parts[4].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fl);
        string builder = parts[7].Trim();
        if (!long.TryParse(parts[8].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long stime) || stime <= 946684800)
            return null;

        DateTimeOffset buildTimeUtc = DateTimeOffset.FromUnixTimeSeconds(stime);
        return new ClamAvCvdHeaderInfo(fileName, buildTimeRaw, buildTimeUtc, version, sigs, fl, builder, stime);
    }

    public static IReadOnlyList<ClamAvCvdHeaderInfo> ReadDatabaseHeaders(string databaseDirectory)
    {
        var headers = new List<ClamAvCvdHeaderInfo>();
        if (!Directory.Exists(databaseDirectory) || HasReparsePointInChain(databaseDirectory)) return headers;

        string[] candidateFiles = ["main.cvd", "main.cld", "daily.cvd", "daily.cld", "bytecode.cvd", "bytecode.cld"];
        foreach (string name in candidateFiles)
        {
            string full = Path.Combine(databaseDirectory, name);
            if (!File.Exists(full)) continue;
            try
            {
                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0) continue;
                byte[] buf = new byte[CvdHeaderLength];
                using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
                int read = fs.Read(buf, 0, buf.Length);
                if (read < CvdHeaderLength) continue;
                var info = ParseCvdHeader(buf, name);
                if (info is not null) headers.Add(info);
            }
            catch { /* fail closed if required DB unreadable */ }
        }
        return headers;
    }

    /// <summary>
    /// Validates a user-selected or curated local path for on-demand scanning (H-01, AC114, AC138).
    /// Rejects UNC paths, Win32 device paths (\\.\, \\?\), Alternate Data Streams (:), reparse points, and relative escapes.
    /// </summary>
    public static (bool IsValid, string? CanonicalPath, string Reason) ValidateScanTargetPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return (false, null, "Caminho de escopo vazio.");
        }

        string trimmed = rawPath.Trim();
        if (trimmed.Length < 3)
        {
            return (false, null, "Caminho local incompleto (ex.: C:\\Pasta).");
        }

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) ||
            trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return (false, null, "Caminhos UNC ou de dispositivo (\\\\... / \\\\.\\ / \\\\?\\) são proibidos no scanner.");
        }

        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            return (false, null, "Sequências relativas de escape (..) não são permitidas.");
        }

        // H-01 safe: Length >= 3 guaranteed above
        if (trimmed.IndexOf(':', 2) >= 0)
        {
            return (false, null, "Alternate Data Streams (ADS) não são permitidos como alvo direto.");
        }

        if (trimmed.IndexOfAny(['|', '&', ';', '`', '>', '<', '\0', '\r', '\n']) >= 0)
        {
            return (false, null, "Caracteres de controle/shell proibidos no caminho.");
        }

        string canonical;
        try
        {
            canonical = Path.GetFullPath(trimmed);
        }
        catch (Exception ex)
        {
            return (false, null, $"Caminho inválido: {ex.Message}");
        }

        if (canonical.Length < 3 || !char.IsAsciiLetter(canonical[0]) || canonical[1] != ':' || canonical[2] != '\\')
        {
            return (false, null, "Somente caminhos locais com letra de unidade (ex.: C:\\Pasta) são aceitos.");
        }

        string root = Path.GetPathRoot(canonical) ?? string.Empty;
        try
        {
            var drive = new DriveInfo(root);
            if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
            {
                return (false, null, $"Tipo de unidade não elegível ({drive.DriveType}).");
            }
        }
        catch
        {
            return (false, null, "Unidade local indisponível.");
        }

        if (!File.Exists(canonical) && !Directory.Exists(canonical))
        {
            return (false, null, "Arquivo ou pasta alvo não encontrado.");
        }

        if (HasReparsePointInChain(canonical))
        {
            return (false, null, "Reparse point / symlink / junction detectado no caminho alvo (bloqueado contra escape).");
        }

        return (true, canonical, "Caminho local validado.");
    }

    public static bool HasReparsePointInChain(string fullPath)
    {
        try
        {
            string? current = fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            while (!string.IsNullOrEmpty(current) && current.Length > 3)
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    {
                        return true;
                    }
                }
                string? parent = Path.GetDirectoryName(current);
                if (string.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
            return false;
        }
        catch
        {
            return true; // fail closed
        }
    }

    /// <summary>
    /// Builds strictly allowlisted ArgumentList for isolated read-only clamscan execution (AC138).
    /// NEVER adds --remove, --move, or --copy. Adds --alert-exceeds-max=yes so size/recursion skips are visible!
    /// </summary>
    public static IReadOnlyList<string> BuildIsolatedClamScanArguments(string databaseDirectory, IReadOnlyList<string> validatedTargets)
    {
        var args = new List<string>
        {
            $"--database={databaseDirectory}",
            "--recursive=yes",
            "--infected",
            "--no-summary=no",
            "--suppress-ok-results",
            "--follow-dir-symlinks=0",
            "--follow-file-symlinks=0",
            "--alert-exceeds-max=yes",
            $"--max-filesize={MaxSingleScanFileMb}M",
            $"--max-scansize={MaxTotalScanSizeMb}M",
            $"--max-recursion={MaxArchiveRecursion}",
            $"--max-dir-recursion={MaxDirectoryRecursion}"
        };

        foreach (string t in validatedTargets) args.Add(t);

        if (Ignite51Contracts.ContainsForbiddenClamAvFlag(args))
        {
            throw new InvalidOperationException("Forbidden ClamAV flag detected in isolated scanner argument builder.");
        }

        return args;
    }

    public static IReadOnlyList<string> GetPriorityAreasScope()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.Startup)
        };

        var valid = new List<string>();
        foreach (string dir in candidates)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var (ok, canonical, _) = ValidateScanTargetPath(dir);
            if (ok && canonical is not null && !valid.Contains(canonical, StringComparer.OrdinalIgnoreCase))
            {
                valid.Add(canonical);
            }
        }
        return valid;
    }

    /// <summary>
    /// Executes an isolated on-demand read-only ClamAV scan gated by MaintenanceQueueService (H-03, AC113-116, AC126, AC137-139).
    /// </summary>
    public async Task<ClamAvScanReport> RunReadOnlyScanAsync(
        string profileName,
        IReadOnlyList<string> rawTargets,
        bool defenderActive = false,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        string scanId = $"scan-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var started = DateTimeOffset.UtcNow;

        var status = InspectEngineStatus(defenderActive);
        if (status.CapabilityState == SecurityEngineCapabilityState.Blocked)
        {
            return new ClamAvScanReport(
                scanId, profileName, string.Join("; ", rawTargets),
                SecurityScanOutcomeKind.Inconclusive, "Bloqueado",
                ExitCode: -1, 0, 0, 1, 0,
                Completed: false, Truncated: false, Cancelled: false, StaleDbWarning: false,
                status.EngineVersion, status.DbVersionSummary,
                started, DateTimeOffset.UtcNow, Array.Empty<ClamAvDetectionFinding>(), status.DiagnosticDetail);
        }

        var validatedTargets = new List<string>();
        int skipped = 0;
        foreach (string target in rawTargets)
        {
            var (ok, canonical, _) = ValidateScanTargetPath(target);
            if (ok && canonical is not null) validatedTargets.Add(canonical);
            else skipped++;
        }

        if (validatedTargets.Count == 0)
        {
            return new ClamAvScanReport(
                scanId, profileName, string.Join("; ", rawTargets),
                SecurityScanOutcomeKind.Inconclusive, "Inconclusivo (escopo inválido)",
                ExitCode: -2, 0, 0, 1, skipped,
                Completed: false, Truncated: false, Cancelled: false,
                StaleDbWarning: status.CapabilityState == SecurityEngineCapabilityState.Limited,
                status.EngineVersion, status.DbVersionSummary,
                started, DateTimeOffset.UtcNow, Array.Empty<ClamAvDetectionFinding>(),
                "Nenhum alvo local válido restou após validação de segurança (UNC/reparse/ADS/escape bloqueados).");
        }

        // H-03 fix: enforce machine-global heavy maintenance lock!
        HeavyLockAcquisitionResult? lockAttempt = null;
        if (_queue is not null)
        {
            lockAttempt = _queue.TryAcquireHeavyJob(
                "ClamAvScan", "security.clamav.scan.scoped", string.Join("; ", validatedTargets),
                manual: true, authorized: true, allowDuringPendingReboot: true);
            if (!lockAttempt.Acquired || lockAttempt.LockLease is null)
            {
                return new ClamAvScanReport(
                    scanId, profileName, string.Join("; ", validatedTargets),
                    SecurityScanOutcomeKind.Inconclusive, "Bloqueado pela fila exclusiva",
                    ExitCode: -3, 0, 0, 0, skipped,
                    Completed: false, Truncated: false, Cancelled: false,
                    StaleDbWarning: status.CapabilityState == SecurityEngineCapabilityState.Limited,
                    status.EngineVersion, status.DbVersionSummary,
                    started, DateTimeOffset.UtcNow, Array.Empty<ClamAvDetectionFinding>(), lockAttempt.Summary);
            }
        }

        try
        {
            var args = BuildIsolatedClamScanArguments(_databaseDir, validatedTargets);
            string clamscanPath = Path.Combine(_engineRootDir, "clamscan.exe");
            var psi = new ProcessStartInfo(clamscanPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = _engineRootDir
            };
            foreach (string arg in args) psi.ArgumentList.Add(arg);

            var runResult = await _processRunner(psi, timeout ?? TimeSpan.FromMinutes(10), ct);
            var report = ParseClamScanOutput(
                scanId, profileName, string.Join("; ", validatedTargets),
                runResult, skipped, status.EngineVersion, status.DbVersionSummary,
                status.CapabilityState == SecurityEngineCapabilityState.Limited,
                started, DateTimeOffset.UtcNow);

            if (_queue is not null && lockAttempt?.Job is not null)
            {
                var jobState = report.Cancelled
                    ? MaintenanceJobState.Cancelled
                    : report.Outcome switch
                    {
                        SecurityScanOutcomeKind.NoDetectionsInScope or SecurityScanOutcomeKind.Detections => MaintenanceJobState.CompletedVerified,
                        SecurityScanOutcomeKind.Partial => MaintenanceJobState.Partial,
                        _ => MaintenanceJobState.Inconclusive
                    };
                _queue.CompleteJob(lockAttempt.Job, jobState, report.Summary, jobState == MaintenanceJobState.CompletedVerified ? 100 : null);
            }
            return report;
        }
        catch (Exception ex)
        {
            if (_queue is not null && lockAttempt?.Job is not null)
            {
                _queue.CompleteJob(lockAttempt.Job, MaintenanceJobState.Failed, $"Exceção no runner ClamAV: {ex.Message}");
            }
            throw;
        }
        finally
        {
            lockAttempt?.LockLease?.Dispose();
        }
    }

    /// <summary>
    /// Faithfully parses clamscan stdout/stderr and exit code into a correlated ClamAvScanReport (H-03, AC116, AC137, AC139).
    /// </summary>
    public static ClamAvScanReport ParseClamScanOutput(
        string scanId,
        string profileName,
        string scopeDescription,
        ClamProcessResult procResult,
        int preSkippedCount,
        string engineVersion,
        string dbVersion,
        bool staleDbWarning,
        DateTimeOffset startedUtc,
        DateTimeOffset finishedUtc)
    {
        var findings = new List<ClamAvDetectionFinding>();
        var dedupKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int scannedFiles = 0;
        int infectedSummary = 0;
        bool sawInfectedSummary = false;
        int summaryErrors = 0;
        int parsedErrorLines = 0;
        int skippedCount = preSkippedCount;
        bool sawSummaryHeader = false;

        string combined = (procResult.StdOut ?? string.Empty) + "\n" + (procResult.StdErr ?? string.Empty);
        using var reader = new StringReader(combined);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0) continue;

            if (trimmed.Contains("SCAN SUMMARY", StringComparison.OrdinalIgnoreCase))
            {
                sawSummaryHeader = true;
                continue;
            }

            var matchFound = InfectedLineRegex.Match(trimmed);
            if (matchFound.Success)
            {
                string foundPath = matchFound.Groups["path"].Value.Trim();
                string sigName = matchFound.Groups["sig"].Value.Trim();
                // H-03: ClamAV --alert-exceeds-max reports Heuristics.Limits.Exceeded as a limit skip, not clean!
                if (sigName.StartsWith("Heuristics.Limits.Exceeded", StringComparison.OrdinalIgnoreCase))
                {
                    skippedCount++;
                    continue;
                }

                string dedup = $"{foundPath}||{sigName}";
                if (!dedupKeys.Add(dedup)) continue;

                (string? sha, long size) = TryComputeFileHashSafe(foundPath);
                findings.Add(new ClamAvDetectionFinding(
                    scanId, "ClamAV", engineVersion, dbVersion,
                    foundPath, sigName, sha, size, finishedUtc));
                continue;
            }

            var mScanned = ScannedFilesRegex.Match(trimmed);
            if (mScanned.Success)
            {
                int.TryParse(mScanned.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out scannedFiles);
                continue;
            }

            var mInfected = InfectedFilesRegex.Match(trimmed);
            if (mInfected.Success)
            {
                if (int.TryParse(mInfected.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out infectedSummary))
                    sawInfectedSummary = true;
                continue;
            }

            var mErrors = TotalErrorsRegex.Match(trimmed);
            if (mErrors.Success)
            {
                int.TryParse(mErrors.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out summaryErrors);
                continue;
            }

            if (trimmed.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Access is denied", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Acesso negado", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Can't open", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Skipped", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Excluded", StringComparison.OrdinalIgnoreCase) ||
                trimmed.Contains("Exceeded", StringComparison.OrdinalIgnoreCase))
            {
                skippedCount++;
            }
            else if (trimmed.StartsWith("LibClamAV Error:", StringComparison.OrdinalIgnoreCase) ||
                     trimmed.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase))
            {
                parsedErrorLines++;
            }
        }

        // H-03 fix: prevent stdout/stderr double-counting; strictly correlate summary infected count with parsed findings
        int errorCount = Math.Max(summaryErrors, parsedErrorLines);
        bool completed = !procResult.TimedOut && !procResult.Cancelled;
        bool truncated = !sawSummaryHeader && completed;
        bool correlated = !sawInfectedSummary || infectedSummary == findings.Count;
        int reportedFindings = Math.Max(findings.Count, infectedSummary);

        var outcome = Ignite51Contracts.ClassifyScanStatus(new ScanClassificationInput(
            ExitCode: procResult.ExitCode,
            FindingsCount: reportedFindings,
            ErrorsCount: errorCount,
            SkippedCount: skippedCount,
            Completed: completed,
            Truncated: truncated,
            Correlated: correlated));

        string outcomeLabel = outcome switch
        {
            SecurityScanOutcomeKind.NoDetectionsInScope => "Nenhuma ameaça detectada no escopo",
            SecurityScanOutcomeKind.Detections => $"Ameaças detectadas ({findings.Count})",
            SecurityScanOutcomeKind.Partial => $"Parcial ({findings.Count} achado(s), {errorCount} erro(s), {skippedCount} ignorado(s))",
            _ => procResult.Cancelled ? "Cancelado (inconclusivo)" : "Inconclusivo"
        };

        string summary = outcome switch
        {
            SecurityScanOutcomeKind.NoDetectionsInScope =>
                $"ClamAV concluiu a leitura de {scannedFiles} arquivo(s) no escopo '{profileName}' sem detecções. Isso não garante ausência universal de malware fora do escopo." +
                (staleDbWarning ? " Aviso: base de definições com mais de 48h." : string.Empty),
            SecurityScanOutcomeKind.Detections =>
                $"ClamAV detectou {findings.Count} item(ns) no escopo '{profileName}' em modo somente leitura. Nenhum arquivo foi removido automaticamente; revise cada item antes de isolar no Cofre.",
            SecurityScanOutcomeKind.Partial =>
                $"Varredura parcial: {findings.Count} detecção(ões), {errorCount} erro(s) e {skippedCount} item(ns) ignorado(s)/sem acesso.",
            _ =>
                $"Resultado inconclusivo (código {procResult.ExitCode}, completo={completed}, truncado={truncated}, correlacionado={correlated}, erros={errorCount}, ignorados={skippedCount})."
        };

        return new ClamAvScanReport(
            scanId, profileName, scopeDescription,
            outcome, outcomeLabel, procResult.ExitCode,
            scannedFiles, findings.Count, errorCount, skippedCount,
            completed, truncated, procResult.Cancelled, staleDbWarning,
            engineVersion, dbVersion, startedUtc, finishedUtc,
            findings, summary);
    }

    /// <summary>
    /// Generates an allowlist-only freshclam.conf pointing strictly to official ClamAV mirrors and protected local DB directory (L-02, AC115, AC150).
    /// </summary>
    public static string GenerateSafeFreshClamConfig(string databaseDirectory)
    {
        if (string.IsNullOrWhiteSpace(databaseDirectory) ||
            databaseDirectory.IndexOfAny(['\r', '\n', '"', '\0']) >= 0)
        {
            throw new ArgumentException("DatabaseDirectory contém caracteres inválidos para freshclam.conf.", nameof(databaseDirectory));
        }

        return string.Join(Environment.NewLine,
            "# Generated by IGNITE 5.1 — allowlisted official FreshClam settings only",
            $"DatabaseDirectory \"{databaseDirectory.Trim()}\"",
            "DatabaseMirror database.clamav.net",
            "Checks 12",
            "ConnectTimeout 30",
            "ReceiveTimeout 60",
            "ScriptedUpdates yes",
            "CompressLocalDatabase no",
            "Bytecode yes");
    }

    public static IReadOnlyList<OptionalComplementDescriptor> GetOptionalComplements(string? engineParentDir = null)
    {
        string root = engineParentDir ?? Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "engines");
        bool yaraPresent = File.Exists(Path.Combine(root, "yara-x", "yr.exe"))
                        && File.Exists(Path.Combine(root, "yara-x", "rules_manifest.verified.json"));

        return
        [
            new OptionalComplementDescriptor(
                Id: "security.yarax.scan",
                Name: "YARA-X (indicadores complementares)",
                Role: "Indicador somente leitura com regras assinadas e licenciadas",
                Installed: yaraPresent,
                LicensedAndGated: yaraPresent,
                CanAuthorizeQuarantine: false,
                StatusLabel: yaraPresent ? "Disponível (somente indicador)" : "Opcional bloqueado (aguardando regras assinadas)",
                PolicyNote: "Achados YARA-X são meramente indicativos e NUNCA autorizam quarentena ou exclusão de arquivos (AC147)."),
            new OptionalComplementDescriptor(
                Id: "security.msert.emergency",
                Name: "Microsoft Safety Scanner (MSERT)",
                Role: "Varredura de emergência não embutida (validade 10 dias)",
                Installed: false,
                LicensedAndGated: false,
                CanAuthorizeQuarantine: false,
                StatusLabel: "Não embutido (download manual oficial com aceite de termos)",
                PolicyNote: "MSERT expira em 10 dias e exige aceite explícito dos termos Microsoft pelo usuário; nunca é embutido ou executado silenciosamente (AC147).")
        ];
    }

    /// <summary>
    /// Validates a staged ZIP archive for Zip-Slip path traversal or invalid chars before extraction (L-02, AC135).
    /// </summary>
    public static bool IsSafeArchiveEntryPath(string stagingRoot, string entryFullName)
    {
        if (string.IsNullOrWhiteSpace(entryFullName) || entryFullName.Contains('\0')) return false;
        if (entryFullName.StartsWith('/') || entryFullName.StartsWith('\\') || entryFullName.Contains(':', StringComparison.Ordinal))
            return false;

        try
        {
            string normalizedRoot = Path.GetFullPath(stagingRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string destination = Path.GetFullPath(Path.Combine(normalizedRoot, entryFullName));
            return destination.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static (string? Sha256, long Size) TryComputeFileHashSafe(string path)
    {
        try
        {
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                return (null, 0);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long size = fs.Length;
            byte[] hash = SHA256.HashData(fs);
            return (Convert.ToHexString(hash), size);
        }
        catch
        {
            return (null, 0);
        }
    }

    private static string ReadFileVersionSafe(string exePath)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            return !string.IsNullOrWhiteSpace(info.ProductVersion)
                ? info.ProductVersion
                : !string.IsNullOrWhiteSpace(info.FileVersion)
                    ? info.FileVersion
                    : "1.x";
        }
        catch { return "Instalado"; }
    }

    private static async Task<ClamProcessResult> RunProcessBoundedAsync(
        ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct)
    {
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Falha ao iniciar processo isolado: {psi.FileName}");

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linkedCts.CancelAfter(timeout);

        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(linkedCts.Token);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(linkedCts.Token);

        try
        {
            await proc.WaitForExitAsync(linkedCts.Token);
            string[] streams = await Task.WhenAll(outTask, errTask);
            return new ClamProcessResult(proc.ExitCode, streams[0], streams[1], TimedOut: false, Cancelled: false);
        }
        catch (OperationCanceledException)
        {
            bool userCancelled = ct.IsCancellationRequested;
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            _ = outTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            _ = errTask.ContinueWith(_ => { }, TaskContinuationOptions.OnlyOnFaulted);
            string partialOut = outTask.IsCompletedSuccessfully ? outTask.Result : string.Empty;
            string partialErr = errTask.IsCompletedSuccessfully ? errTask.Result : string.Empty;
            return new ClamProcessResult(-1, partialOut, partialErr, TimedOut: !userCancelled, Cancelled: userCancelled);
        }
    }
}
