using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;
using Nexcore.Core.Safety;
using Nexcore.Recovery;

namespace Nexcore.Windows.Services;

public sealed record QuarantineFileIdentitySnapshot(
    string CanonicalPath,
    string? Sha256,
    long FileSizeBytes,
    uint VolumeSerialNumber,
    ulong FileIndex,
    uint LinkCount,
    QuarantineIdentityChecks Checks);

public sealed record QuarantineOperationResult(
    bool Succeeded,
    QuarantineTransactionState State,
    string ReasonCode,
    QuarantineVaultRecord? Record,
    QuarantineFileIdentitySnapshot? Identity,
    string Summary);

/// <summary>
/// Fault injection hooks strictly for automated fail-closed verification (AC142, AC143).
/// Production instances leave all hooks null.
/// </summary>
public sealed class QuarantineFaultInjectionHooks
{
    public bool FailJournalWrite { get; init; }
    public bool FailEncryptedCopy { get; init; }
    public bool FailDurableFlush { get; init; }
    public bool FailOriginalRemoval { get; init; }
    public bool FailPostReadback { get; init; }
    public Action<string>? BeforePreRemovalIdentityRevalidation { get; init; }
}

/// <summary>
/// Separate transactional IGNITE Quarantine Vault exclusive to confirmed ClamAV detections (F27; AC140-AC144).
/// HARDENED (C-01, H-01, H-02, M-02):
/// - Opens source via Win32 CreateFileW with FILE_FLAG_OPEN_REPARSE_POINT so symlinks/junctions are NEVER followed.
/// - Verifies ALL 10 Win32 identity checks (including mandatory AuthorizedScope != null, local Fixed/Removable drive,
///   nNumberOfLinks == 1, handle attribute != REPARSE_POINT, non-active, non-protected OS/vault/recovery path).
/// - Deletes original strictly BY OPEN HANDLE via SetFileInformationByHandle(FileDispositionInfo) while holding
///   the exclusive DELETE|READ handle and verifying VolumeSerialNumber + FileIndex + nNumberOfLinks == 1 + SHA-256
///   (completely eliminating path-based TOCTOU swap races — SafeHandleUsed is 100% truthful!).
/// - Enforces 100 MiB memory cap, single pre-sized buffer (no MemoryStream duplicate), ZeroMemory in finally.
/// - Re-evaluates ClamAV engine readiness and acquires global heavy lock when services are provided.
/// - Purge verifies SQLite record SHA-256 integrity + containment inside _vaultDirectory + .igq extension.
/// - Intentionally provides ZERO method to restore malware to disk.
/// </summary>
public sealed class QuarantineVaultService
{
    private static readonly byte[] ContainerMagic = "IGQ1"u8.ToArray();
    private static readonly byte[] DpapiEntropy = "IGNITE-5.1-QUARANTINE-VAULT-ENTROPY-V1"u8.ToArray();
    private const byte ContainerVersion = 1;
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    private const long MaxQuarantineFileBytes = 100L * 1024 * 1024; // 100 MiB hard cap (M-02)

    // Win32 CreateFileW & SetFileInformationByHandle constants (C-01)
    private const uint GENERIC_READ = 0x80000000;
    private const uint DELETE = 0x00010000;
    private const uint FILE_READ_ATTRIBUTES = 0x0080;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint FILE_ATTRIBUTE_DEVICE = 0x40;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    private const int FileDispositionInfo = 4;

    private static readonly HashSet<string> ProtectedCriticalExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".sys", ".cat", ".mui"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public FILETIME ftCreationTime;
        public FILETIME ftLastAccessTime;
        public FILETIME ftLastWriteTime;
        public uint dwVolumeSerialNumber;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint nNumberOfLinks;
        public uint nFileIndexHigh;
        public uint nFileIndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILE_DISPOSITION_INFO
    {
        public byte DeleteFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public nint pbData;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle hFile, out BY_HANDLE_FILE_INFORMATION lpFileInformation);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(
        SafeFileHandle hFile,
        int fileInformationClass,
        ref FILE_DISPOSITION_INFO lpFileInformation,
        uint dwBufferSize);

    [DllImport("crypt32.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    private readonly RecoveryJournalStore _journal;
    private readonly string _vaultDirectory;
    private readonly QuarantineFaultInjectionHooks? _faultHooks;
    private readonly ClamAvEngineService? _engine;
    private readonly MaintenanceQueueService? _queue;

    public QuarantineVaultService(
        RecoveryJournalStore journal,
        string? vaultDirectory = null,
        QuarantineFaultInjectionHooks? faultHooks = null,
        ClamAvEngineService? engine = null,
        MaintenanceQueueService? queue = null)
    {
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
        _vaultDirectory = string.IsNullOrWhiteSpace(vaultDirectory)
            ? Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "quarantine")
            : vaultDirectory;
        _faultHooks = faultHooks;
        _engine = engine;
        _queue = queue;
    }

    public string VaultDirectory => _vaultDirectory;

    public IReadOnlyList<QuarantineVaultRecord> ListVaultItems(int limit = 200) =>
        _journal.GetQuarantineRecords(limit);

    /// <summary>
    /// Evaluates all 10 mandatory Win32 identity &amp; safety checks against a candidate file path (C-01, H-01, H-02, AC140-AC141).
    /// Fails closed when authorizedScopeRoot is null/empty or when the drive is a network share.
    /// </summary>
    public static QuarantineFileIdentitySnapshot InspectFileIdentity(
        string rawPath,
        string? expectedSha256,
        string? authorizedScopeRoot)
    {
        string trimmed = rawPath?.Trim() ?? string.Empty;
        bool noUnc = trimmed.Length >= 3
            && !trimmed.StartsWith(@"\\", StringComparison.Ordinal)
            && !trimmed.StartsWith("//", StringComparison.Ordinal);

        // H-01 fix: guard Length > 2 before IndexOf(':', 2)
        bool noAds = trimmed.Length >= 3 && trimmed.IndexOf(':', 2) < 0;

        string canonical;
        try
        {
            canonical = noUnc ? Path.GetFullPath(trimmed) : trimmed;
        }
        catch
        {
            return BuildFailedSnapshot(trimmed, noUnc, noAds);
        }

        // H-02 fix: require local Fixed or Removable drive letter (reject DriveType.Network mapped shares!)
        bool isLocalDrive = false;
        if (noUnc && canonical.Length >= 3 && char.IsAsciiLetter(canonical[0]) && canonical[1] == ':' && canonical[2] == '\\')
        {
            try
            {
                var drive = new DriveInfo(canonical[..3]);
                isLocalDrive = drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable;
            }
            catch { isLocalDrive = false; }
        }

        bool noReparse = noUnc && isLocalDrive && !ClamAvEngineService.HasReparsePointInChain(canonical);
        bool noProtected = noUnc && !IsProtectedSystemFile(canonical);

        // H-02 fix: AuthorizedScope fails CLOSED when authorizedScopeRoot is null/whitespace!
        bool authorizedScope = false;
        if (noUnc && !string.IsNullOrWhiteSpace(authorizedScopeRoot))
        {
            try
            {
                string normRoot = Path.GetFullPath(authorizedScopeRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string normTarget = Path.GetFullPath(canonical);
                authorizedScope = normTarget.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase)
                               || string.Equals(normTarget, normRoot.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            }
            catch { authorizedScope = false; }
        }

        if (!noUnc || !noAds || !noReparse || !isLocalDrive || !File.Exists(canonical))
        {
            return new QuarantineFileIdentitySnapshot(
                canonical, null, 0, 0, 0, 0,
                new QuarantineIdentityChecks(
                    LocalRegularFile: false,
                    AuthorizedScope: authorizedScope,
                    HandleIdentity: false,
                    Hash: false,
                    NotActive: false,
                    NoProtectedFile: noProtected,
                    NoReparse: noReparse,
                    NoHardlink: false,
                    NoAds: noAds,
                    NoUnc: noUnc));
        }

        // C-01 fix: open directly with FILE_FLAG_OPEN_REPARSE_POINT and shareMode=0 (exclusive)
        using var handle = CreateFileW(
            canonical,
            GENERIC_READ | FILE_READ_ATTRIBUTES | SYNCHRONIZE,
            dwShareMode: 0,
            nint.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OPEN_REPARSE_POINT,
            nint.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            // ERROR_SHARING_VIOLATION (32) or ERROR_LOCK_VIOLATION (33) => active/locked file
            bool locked = err is 32 or 33;
            return new QuarantineFileIdentitySnapshot(
                canonical, null, 0, 0, 0, 0,
                new QuarantineIdentityChecks(
                    LocalRegularFile: locked,
                    AuthorizedScope: authorizedScope,
                    HandleIdentity: false,
                    Hash: false,
                    NotActive: false,
                    NoProtectedFile: noProtected,
                    NoReparse: noReparse,
                    NoHardlink: false,
                    NoAds: noAds,
                    NoUnc: noUnc));
        }

        if (!GetFileInformationByHandle(handle, out var info))
        {
            return BuildFailedSnapshot(canonical, noUnc, noAds, noProtected, noReparse, authorizedScope);
        }

        bool handleNotReparse = (info.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0;
        bool isRegularFile = isLocalDrive
            && (info.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_DEVICE | FILE_ATTRIBUTE_REPARSE_POINT)) == 0;
        bool noHardlink = info.nNumberOfLinks == 1;
        ulong fileIndex = ((ulong)info.nFileIndexHigh << 32) | info.nFileIndexLow;
        long size = ((long)info.nFileSizeHigh << 32) | info.nFileSizeLow;

        if (!isRegularFile || !handleNotReparse || size > MaxQuarantineFileBytes)
        {
            return new QuarantineFileIdentitySnapshot(
                canonical, null, size, info.dwVolumeSerialNumber, fileIndex, info.nNumberOfLinks,
                new QuarantineIdentityChecks(
                    LocalRegularFile: isRegularFile && size <= MaxQuarantineFileBytes,
                    AuthorizedScope: authorizedScope,
                    HandleIdentity: fileIndex != 0,
                    Hash: false,
                    NotActive: true,
                    NoProtectedFile: noProtected,
                    NoReparse: noReparse && handleNotReparse,
                    NoHardlink: noHardlink,
                    NoAds: noAds,
                    NoUnc: noUnc));
        }

        try
        {
            using var fs = new FileStream(handle, FileAccess.Read);
            string computedSha = Convert.ToHexString(SHA256.HashData(fs));
            bool hashMatches = !string.IsNullOrWhiteSpace(expectedSha256)
                && string.Equals(computedSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);

            var checks = new QuarantineIdentityChecks(
                LocalRegularFile: true,
                AuthorizedScope: authorizedScope,
                HandleIdentity: fileIndex != 0,
                Hash: hashMatches,
                NotActive: true,
                NoProtectedFile: noProtected,
                NoReparse: noReparse && handleNotReparse,
                NoHardlink: noHardlink,
                NoAds: noAds,
                NoUnc: noUnc);

            return new QuarantineFileIdentitySnapshot(
                canonical, computedSha, size, info.dwVolumeSerialNumber, fileIndex, info.nNumberOfLinks, checks);
        }
        catch
        {
            return BuildFailedSnapshot(canonical, noUnc, noAds, noProtected, noReparse, authorizedScope);
        }
    }

    /// <summary>
    /// Isolates a single confirmed ClamAV finding into the encrypted IGNITE Quarantine Vault (R2 explicit consent per item).
    /// C-01: Uses handle-based deletion via SetFileInformationByHandle(FileDispositionInfo) after identity revalidation.
    /// Fails closed before removing the original if any step fails (AC140-AC143).
    /// </summary>
    public QuarantineOperationResult IsolateConfirmedFinding(
        ClamAvDetectionFinding finding,
        SecurityEngineCapabilityState engineCapabilityState,
        bool explicitItemConsent,
        string? authorizedScopeRoot)
    {
        ArgumentNullException.ThrowIfNull(finding);

        // H-02: if ClamAvEngineService is injected, re-evaluate engine readiness at mutation time (never trust stale UI state)
        var effectiveEngineState = _engine is not null
            ? _engine.InspectEngineStatus().CapabilityState
            : engineCapabilityState;

        bool isConfirmedClamAv = string.Equals(finding.EngineName, "ClamAV", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(finding.ScanId)
            && !string.IsNullOrWhiteSpace(finding.DetectionName);

        var identityBefore = InspectFileIdentity(finding.FilePath, finding.FileSha256, authorizedScopeRoot);

        bool gateOk = Ignite51Contracts.EvaluateQuarantineGate(
            effectiveEngineState,
            confirmedDetection: isConfirmedClamAv,
            explicitItemConsent: explicitItemConsent,
            identityChecks: identityBefore.Checks);

        if (!gateOk)
        {
            string failed = identityBefore.Checks.AllPassed
                ? $"engine={effectiveEngineState}, confirmed={isConfirmedClamAv}, consent={explicitItemConsent}"
                : $"identidade={string.Join(",", identityBefore.Checks.FailedChecks())}";
            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "QUARANTINE_GATE_DENIED", null, identityBefore,
                $"Isolamento bloqueado pelo portão de segurança: {failed}.");
        }

        // H-02: Acquire machine-global heavy lock when MaintenanceQueueService is wired
        HeavyLockAcquisitionResult? lockLease = null;
        if (_queue is not null)
        {
            lockLease = _queue.TryAcquireHeavyJob(
                "QuarantineIsolate", "security.vault.isolate", identityBefore.CanonicalPath,
                manual: true, authorized: explicitItemConsent, allowDuringPendingReboot: true);
            if (!lockLease.Acquired || lockLease.LockLease is null)
            {
                return new QuarantineOperationResult(
                    false, QuarantineTransactionState.Blocked, lockLease.ReasonCode, null, identityBefore, lockLease.Summary);
            }
        }

        try
        {
            var opResult = ExecuteIsolationTransaction(finding, identityBefore, authorizedScopeRoot);
            if (_queue is not null && lockLease?.Job is not null)
            {
                var jobState = opResult.State switch
                {
                    QuarantineTransactionState.IsolatedVerified => MaintenanceJobState.CompletedVerified,
                    QuarantineTransactionState.Partial => MaintenanceJobState.Partial,
                    QuarantineTransactionState.Inconclusive => MaintenanceJobState.Inconclusive,
                    _ => MaintenanceJobState.Blocked
                };
                _queue.CompleteJob(lockLease.Job, jobState, opResult.Summary, opResult.Succeeded ? 100 : null);
            }
            return opResult;
        }
        finally
        {
            lockLease?.LockLease?.Dispose();
        }
    }

    private QuarantineOperationResult ExecuteIsolationTransaction(
        ClamAvDetectionFinding finding,
        QuarantineFileIdentitySnapshot identityBefore,
        string? authorizedScopeRoot)
    {
        EnsureHardenedVaultDirectory();

        string vaultId = $"igq-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        string vaultFinalPath = Path.Combine(_vaultDirectory, $"{vaultId}.igq");
        string vaultTempPath = Path.Combine(_vaultDirectory, $"{vaultId}.igq.tmp");
        var created = DateTimeOffset.UtcNow;

        // Step 1: Durable SQLite journal entry BEFORE touching files
        bool journalWritten = false;
        try
        {
            if (_faultHooks?.FailJournalWrite == true) throw new IOException("Injected journal write failure.");
            var prepared = QuarantineVaultRecord.Create(
                finding.ScanId, finding.EngineName, finding.EngineVersion, finding.DbVersion,
                finding.DetectionName, identityBefore.CanonicalPath, identityBefore.Sha256!,
                identityBefore.FileSizeBytes, vaultFinalPath, string.Empty,
                QuarantineTransactionState.Prepared,
                "Transação iniciada no journal antes da cópia cifrada.",
                existingVaultId: vaultId, createdUtc: created);
            _journal.UpsertQuarantineRecord(prepared);
            journalWritten = true;
        }
        catch (Exception ex)
        {
            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "JOURNAL_WRITE_FAILED", null, identityBefore,
                $"Falha ao gravar journal antes da quarentena (arquivo original preservado): {ex.Message}");
        }

        // Step 2: Open with FILE_FLAG_OPEN_REPARSE_POINT, read directly into single buffer (M-02), encrypt AES-256-GCM + DPAPI, durable Flush(true)
        bool encryptedCopied = false;
        bool hashVerified = false;
        bool durableFlush = false;
        string vaultSha256 = string.Empty;
        byte[]? plaintext = null;

        try
        {
            if (_faultHooks?.FailEncryptedCopy == true) throw new IOException("Injected encrypted copy failure (disk full).");

            using (var srcHandle = CreateFileW(
                identityBefore.CanonicalPath,
                GENERIC_READ | FILE_READ_ATTRIBUTES | SYNCHRONIZE,
                dwShareMode: 0,
                nint.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                nint.Zero))
            {
                if (srcHandle.IsInvalid || !GetFileInformationByHandle(srcHandle, out var handleInfo))
                {
                    throw new IOException("Falha ao abrir handle seguro (anti-reparse) da origem.");
                }

                ulong hIndex = ((ulong)handleInfo.nFileIndexHigh << 32) | handleInfo.nFileIndexLow;
                long hSize = ((long)handleInfo.nFileSizeHigh << 32) | handleInfo.nFileSizeLow;
                if ((handleInfo.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0 ||
                    handleInfo.nNumberOfLinks != 1 ||
                    handleInfo.dwVolumeSerialNumber != identityBefore.VolumeSerialNumber ||
                    hIndex != identityBefore.FileIndex ||
                    hSize > MaxQuarantineFileBytes)
                {
                    throw new InvalidOperationException("File identity changed or size exceeded while opening source handle.");
                }

                // M-02 fix: single pre-sized buffer (no unzeroed MemoryStream internal copy)
                plaintext = new byte[hSize];
                using var src = new FileStream(srcHandle, FileAccess.Read);
                src.ReadExactly(plaintext, 0, plaintext.Length);
            }

            string readSha = Convert.ToHexString(SHA256.HashData(plaintext));
            if (!string.Equals(readSha, identityBefore.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Source SHA-256 mismatch during encrypted capture.");
            }
            hashVerified = true;

            byte[] containerBytes = EncryptToIgqContainer(plaintext);

            using (var dst = new FileStream(vaultTempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                dst.Write(containerBytes, 0, containerBytes.Length);
                if (_faultHooks?.FailDurableFlush == true) throw new IOException("Injected Flush(true) durability failure.");
                dst.Flush(flushToDisk: true);
                durableFlush = true;
            }

            vaultSha256 = Convert.ToHexString(SHA256.HashData(containerBytes));
            File.Move(vaultTempPath, vaultFinalPath, overwrite: false);
            encryptedCopied = true;

            var copiedRecord = QuarantineVaultRecord.Create(
                finding.ScanId, finding.EngineName, finding.EngineVersion, finding.DbVersion,
                finding.DetectionName, identityBefore.CanonicalPath, identityBefore.Sha256!,
                identityBefore.FileSizeBytes, vaultFinalPath, vaultSha256,
                QuarantineTransactionState.Copied,
                "Cópia cifrada AES-256-GCM + DPAPI concluída e persistida com Flush durável.",
                existingVaultId: vaultId, createdUtc: created, updatedUtc: DateTimeOffset.UtcNow);
            _journal.UpsertQuarantineRecord(copiedRecord);
        }
        catch (Exception ex)
        {
            TryDeleteTempSafe(vaultTempPath);
            TryDeleteTempSafe(vaultFinalPath);
            var blockedRec = QuarantineVaultRecord.Create(
                finding.ScanId, finding.EngineName, finding.EngineVersion, finding.DbVersion,
                finding.DetectionName, identityBefore.CanonicalPath, identityBefore.Sha256!,
                identityBefore.FileSizeBytes, string.Empty, string.Empty,
                QuarantineTransactionState.Blocked,
                $"Transação interrompida antes da remoção do original: {ex.Message}",
                existingVaultId: vaultId, createdUtc: created, updatedUtc: DateTimeOffset.UtcNow);
            _journal.UpsertQuarantineRecord(blockedRec);

            var outcomeFail = Ignite51Contracts.EvaluateQuarantineTransaction(new QuarantineTransactionInput(
                GateOk: true, journalWritten, encryptedCopied, hashVerified, durableFlush,
                IdentityRevalidated: false, SafeHandleUsed: false, OriginalRemoved: false, ReadbackConfirmed: false));
            return new QuarantineOperationResult(
                false, outcomeFail.State, outcomeFail.ReasonCode, blockedRec, identityBefore,
                $"Quarentena abortada com segurança (original intacto): {ex.Message}");
        }
        finally
        {
            // M-02 fix: ALWAYS zero plaintext buffer even if encryption or flush threw
            if (plaintext is not null) CryptographicOperations.ZeroMemory(plaintext);
        }

        // Step 3 + Step 4 (C-01 FIX): Hold a SINGLE exclusive DELETE|READ|FILE_FLAG_OPEN_REPARSE_POINT handle,
        // re-validate VolumeSerialNumber + FileIndex + nNumberOfLinks==1 + non-reparse + SHA-256 ON THAT EXACT HANDLE,
        // and mark for deletion via SetFileInformationByHandle(FileDispositionInfo) before closing! ZERO TOCTOU window!
        _faultHooks?.BeforePreRemovalIdentityRevalidation?.Invoke(identityBefore.CanonicalPath);

        bool identityRevalidated = false;
        bool safeHandleUsed = false;
        bool originalRemoved = false;
        string? removeError = null;

        if (!ClamAvEngineService.HasReparsePointInChain(identityBefore.CanonicalPath))
        {
            using var delHandle = CreateFileW(
                identityBefore.CanonicalPath,
                GENERIC_READ | DELETE | FILE_READ_ATTRIBUTES | SYNCHRONIZE,
                dwShareMode: 0,
                nint.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OPEN_REPARSE_POINT,
                nint.Zero);

            if (!delHandle.IsInvalid && GetFileInformationByHandle(delHandle, out var delInfo))
            {
                ulong delIndex = ((ulong)delInfo.nFileIndexHigh << 32) | delInfo.nFileIndexLow;
                bool handleIdentityMatch = (delInfo.dwFileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_DEVICE | FILE_ATTRIBUTE_REPARSE_POINT)) == 0
                    && delInfo.nNumberOfLinks == 1
                    && delInfo.dwVolumeSerialNumber == identityBefore.VolumeSerialNumber
                    && delIndex == identityBefore.FileIndex;

                if (handleIdentityMatch)
                {
                    using var verifyStream = new FileStream(delHandle, FileAccess.Read, bufferSize: 4096, isAsync: false);
                    string finalSha = Convert.ToHexString(SHA256.HashData(verifyStream));
                    identityRevalidated = string.Equals(finalSha, identityBefore.Sha256, StringComparison.OrdinalIgnoreCase);

                    if (identityRevalidated)
                    {
                        safeHandleUsed = true;
                        if (_faultHooks?.FailOriginalRemoval == true)
                        {
                            removeError = "Injected original removal failure.";
                            originalRemoved = false;
                        }
                        else
                        {
                            var disp = new FILE_DISPOSITION_INFO { DeleteFile = 1 };
                            if (SetFileInformationByHandle(delHandle, FileDispositionInfo, ref disp, (uint)Marshal.SizeOf<FILE_DISPOSITION_INFO>()))
                            {
                                originalRemoved = true;
                            }
                            else
                            {
                                removeError = $"SetFileInformationByHandle falhou (Win32 {Marshal.GetLastWin32Error()}).";
                                originalRemoved = false;
                            }
                        }
                    }
                }
            }
        }

        if (!identityRevalidated)
        {
            TryDeleteTempSafe(vaultFinalPath);
            var raceRec = QuarantineVaultRecord.Create(
                finding.ScanId, finding.EngineName, finding.EngineVersion, finding.DbVersion,
                finding.DetectionName, identityBefore.CanonicalPath, identityBefore.Sha256!,
                identityBefore.FileSizeBytes, string.Empty, string.Empty,
                QuarantineTransactionState.Blocked,
                "Bloqueado na revalidação por handle pré-remoção (TOCTOU: identidade, hash, reparse ou links alterados).",
                existingVaultId: vaultId, createdUtc: created, updatedUtc: DateTimeOffset.UtcNow);
            _journal.UpsertQuarantineRecord(raceRec);

            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "PRE_REMOVAL_IDENTITY_MISMATCH", raceRec, identityBefore,
                "Remoção do original bloqueada: o arquivo mudou antes da revalidação exclusiva por handle (proteção TOCTOU).");
        }

        // Step 5: Independent post-removal readback (after delHandle closed & OS committed disposition delete)
        bool readbackConfirmed = false;
        if (originalRemoved && _faultHooks?.FailPostReadback != true)
        {
            bool originalGone = !File.Exists(identityBefore.CanonicalPath);
            bool vaultExists = File.Exists(vaultFinalPath);
            bool vaultDigestMatches = vaultExists && VerifyFileSha256(vaultFinalPath, vaultSha256);
            readbackConfirmed = originalGone && vaultExists && vaultDigestMatches;
        }

        var txOutcome = Ignite51Contracts.EvaluateQuarantineTransaction(new QuarantineTransactionInput(
            GateOk: true,
            JournalWritten: journalWritten,
            EncryptedCopied: encryptedCopied,
            HashVerified: hashVerified,
            DurableFlush: durableFlush,
            IdentityRevalidated: identityRevalidated,
            SafeHandleUsed: safeHandleUsed,
            OriginalRemoved: originalRemoved,
            ReadbackConfirmed: readbackConfirmed));

        string finalSummary = txOutcome.State switch
        {
            QuarantineTransactionState.IsolatedVerified =>
                $"Arquivo isolado e verificado no Cofre IGNITE ({vaultId}.igq, AES-256-GCM + DPAPI); original removido por handle seguro com readback confirmado.",
            QuarantineTransactionState.Partial =>
                $"Parcial: cópia cifrada durável salva no Cofre ({vaultId}.igq), porém a remoção por handle falhou ({removeError}).",
            QuarantineTransactionState.Inconclusive =>
                $"Inconclusivo: cópia cifrada existe no Cofre ({vaultId}.igq), mas o readback pós-remoção não confirmou o estado final.",
            _ => $"Bloqueado ({txOutcome.ReasonCode})."
        };

        var finalRecord = QuarantineVaultRecord.Create(
            finding.ScanId, finding.EngineName, finding.EngineVersion, finding.DbVersion,
            finding.DetectionName, identityBefore.CanonicalPath, identityBefore.Sha256!,
            identityBefore.FileSizeBytes, vaultFinalPath, vaultSha256,
            txOutcome.State, finalSummary,
            existingVaultId: vaultId, createdUtc: created, updatedUtc: DateTimeOffset.UtcNow);
        _journal.UpsertQuarantineRecord(finalRecord);

        return new QuarantineOperationResult(
            txOutcome.State == QuarantineTransactionState.IsolatedVerified,
            txOutcome.State,
            txOutcome.ReasonCode,
            finalRecord,
            identityBefore,
            finalSummary);
    }

    /// <summary>
    /// Permanently and irreversibly discards an encrypted item from the IGNITE Quarantine Vault (R2 consent, H-02, AC144).
    /// Verifies SQLite SHA-256 record integrity AND containment inside _vaultDirectory + .igq extension before deleting.
    /// Intentionally does NOT restore any quarantined item to the filesystem.
    /// </summary>
    public QuarantineOperationResult PurgeVaultItem(string vaultId, bool explicitIrreversibleConsent)
    {
        if (!explicitIrreversibleConsent)
        {
            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "CONSENT_REQUIRED", null, null,
                "Descarte definitivo (R2) requer consentimento explícito do usuário.");
        }

        var existing = _journal.GetQuarantineRecordById(vaultId);
        if (existing is null)
        {
            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "VAULT_ITEM_NOT_FOUND", null, null,
                $"Item {vaultId} não localizado no registro do Cofre.");
        }

        // H-02 fix: verify tamper-evident SQLite digest before trusting VaultFilePath!
        if (!existing.VerifyIntegrity())
        {
            return new QuarantineOperationResult(
                false, QuarantineTransactionState.Blocked, "VAULT_RECORD_TAMPERED", existing, null,
                "Registro do cofre no SQLite falhou na verificação de integridade SHA-256; exclusão abortada.");
        }

        if (!string.IsNullOrWhiteSpace(existing.VaultFilePath))
        {
            if (!SafetyPolicy.IsSafeContainedPath(existing.VaultFilePath, [_vaultDirectory]) ||
                !existing.VaultFilePath.EndsWith(".igq", StringComparison.OrdinalIgnoreCase))
            {
                return new QuarantineOperationResult(
                    false, QuarantineTransactionState.Blocked, "VAULT_PATH_OUT_OF_BOUNDS", existing, null,
                    "Caminho do contêiner fora do diretório do Cofre ou extensão inválida; exclusão bloqueada.");
            }

            if (File.Exists(existing.VaultFilePath))
            {
                if (ClamAvEngineService.HasReparsePointInChain(existing.VaultFilePath))
                {
                    return new QuarantineOperationResult(
                        false, QuarantineTransactionState.Blocked, "VAULT_REPARSE_DETECTED", existing, null,
                        "Reparse point detectado no diretório do cofre; exclusão abortada.");
                }

                try
                {
                    File.Delete(existing.VaultFilePath);
                }
                catch (Exception ex)
                {
                    return new QuarantineOperationResult(
                        false, QuarantineTransactionState.Inconclusive, "PURGE_DELETE_ERROR", existing, null,
                        $"Falha ao remover contêiner cifrado do cofre: {ex.Message}");
                }
            }
        }

        bool gone = string.IsNullOrWhiteSpace(existing.VaultFilePath) || !File.Exists(existing.VaultFilePath);
        var updated = QuarantineVaultRecord.Create(
            existing.ScanId, existing.EngineName, existing.EngineVersion, existing.DbVersion,
            existing.DetectionName, existing.OriginalPath, existing.OriginalSha256, existing.OriginalSizeBytes,
            string.Empty, string.Empty,
            gone ? QuarantineTransactionState.Purged : QuarantineTransactionState.Inconclusive,
            gone ? "Item descartado definitivamente do Cofre IGNITE (irreversível)." : "Readback não confirmou exclusão do contêiner.",
            existingVaultId: existing.VaultId, createdUtc: existing.CreatedUtc, updatedUtc: DateTimeOffset.UtcNow);
        _journal.UpsertQuarantineRecord(updated);

        return new QuarantineOperationResult(
            gone, updated.State, gone ? "PURGED_VERIFIED" : "PURGE_INCONCLUSIVE", updated, null, updated.Summary);
    }

    private static byte[] EncryptToIgqContainer(byte[] plaintext)
    {
        byte[] key = RandomNumberGenerator.GetBytes(32); // AES-256
        byte[] nonce = RandomNumberGenerator.GetBytes(12); // 96-bit GCM nonce
        byte[] tag = new byte[16];
        byte[] ciphertext = new byte[plaintext.Length];

        try
        {
            using var aes = new AesGcm(key, tagSizeInBytes: 16);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, ContainerMagic);

            byte[] wrappedKey = ProtectKeyWithDpapi(key);

            using var ms = new MemoryStream(ContainerMagic.Length + 1 + 4 + wrappedKey.Length + nonce.Length + tag.Length + ciphertext.Length);
            using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
            bw.Write(ContainerMagic);
            bw.Write(ContainerVersion);
            bw.Write(wrappedKey.Length);
            bw.Write(wrappedKey);
            bw.Write(nonce);
            bw.Write(tag);
            bw.Write(ciphertext);
            bw.Flush();
            return ms.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] ProtectKeyWithDpapi(byte[] keyBytes)
    {
        nint inPtr = Marshal.AllocHGlobal(keyBytes.Length);
        nint entPtr = Marshal.AllocHGlobal(DpapiEntropy.Length);
        DATA_BLOB outBlob = default;

        try
        {
            Marshal.Copy(keyBytes, 0, inPtr, keyBytes.Length);
            Marshal.Copy(DpapiEntropy, 0, entPtr, DpapiEntropy.Length);

            var inBlob = new DATA_BLOB { cbData = keyBytes.Length, pbData = inPtr };
            var entBlob = new DATA_BLOB { cbData = DpapiEntropy.Length, pbData = entPtr };

            if (!CryptProtectData(ref inBlob, "IGNITE51-VAULT-KEY", ref entBlob, nint.Zero, nint.Zero, CRYPTPROTECT_UI_FORBIDDEN, out outBlob))
            {
                int err = Marshal.GetLastWin32Error();
                throw new CryptographicException($"CryptProtectData falhou (Win32 {err}).");
            }

            byte[] protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
            return protectedBytes;
        }
        finally
        {
            for (int i = 0; i < keyBytes.Length; i++) Marshal.WriteByte(inPtr, i, 0);
            Marshal.FreeHGlobal(inPtr);
            Marshal.FreeHGlobal(entPtr);
            if (outBlob.pbData != nint.Zero) LocalFree(outBlob.pbData);
        }
    }

    private void EnsureHardenedVaultDirectory()
    {
        if (ClamAvEngineService.HasReparsePointInChain(_vaultDirectory))
        {
            throw new InvalidOperationException("Diretório do Cofre contém reparse point na cadeia de ancestrais.");
        }

        var di = Directory.CreateDirectory(_vaultDirectory);
        try
        {
            var sec = new DirectorySecurity();
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            var currentSid = WindowsIdentity.GetCurrent().User;
            if (currentSid is not null)
            {
                sec.AddAccessRule(new FileSystemAccessRule(
                    currentSid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            }
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            sec.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            di.SetAccessControl(sec);
        }
        catch { /* Non-NTFS or restricted sandbox test folder */ }
    }

    private static bool IsProtectedSystemFile(string canonicalPath)
    {
        string sysRoot = (Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\").TrimEnd('\\') + "\\";
        string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\') + "\\";
        string igniteData = BrandMigrationService.GetIgniteDataDirectory().TrimEnd('\\') + "\\";

        string[] prefixes =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\",
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\') + "\\",
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\') + "\\",
            commonAppData + @"Microsoft\Windows Defender\",
            sysRoot + @"System Volume Information\",
            sysRoot + @"Recovery\",
            igniteData + @"recovery\",
            igniteData + @"quarantine\"
        ];

        foreach (string prefix in prefixes)
        {
            if (prefix.Length > 2 && canonicalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        string fileName = Path.GetFileName(canonicalPath);
        if (fileName.Equals("bootmgr", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("ntoskrnl.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return ProtectedCriticalExtensions.Contains(Path.GetExtension(canonicalPath));
    }

    private static bool VerifyFileSha256(string path, string expectedHex)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            string actual = Convert.ToHexString(SHA256.HashData(fs));
            return string.Equals(actual, expectedHex, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static void TryDeleteTempSafe(string path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }

    private static QuarantineFileIdentitySnapshot BuildFailedSnapshot(
        string path, bool noUnc, bool noAds, bool noProtected = false, bool noReparse = false, bool authorizedScope = false) =>
        new(path, null, 0, 0, 0, 0,
            new QuarantineIdentityChecks(
                LocalRegularFile: false,
                AuthorizedScope: authorizedScope,
                HandleIdentity: false,
                Hash: false,
                NotActive: false,
                NoProtectedFile: noProtected,
                NoReparse: noReparse,
                NoHardlink: false,
                NoAds: noAds,
                NoUnc: noUnc));
}
