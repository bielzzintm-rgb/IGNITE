using Nexcore.Core.Safety;

namespace Nexcore.Windows.Services;

public sealed record TempCleanupCandidate(
    string FullPath,
    string Category,
    long SizeBytes,
    DateTimeOffset LastWriteUtc,
    bool IsReparsePoint,
    bool IsInUse,
    bool IsEligible,
    string StatusNote);

public sealed record TempScanSummary(
    IReadOnlyList<TempCleanupCandidate> Items,
    long TotalEligibleBytes,
    int EligibleCount,
    int SkippedReparseCount,
    int SkippedInUseCount,
    DateTimeOffset ScannedUtc);

public sealed record SafeDeleteOutcome(
    int DeletedCount,
    long ReclaimedBytes,
    int SkippedCount,
    IReadOnlyList<string> Notes);

/// <summary>
/// Safe storage cleanup preview and reparse-point-hardened deletion (F11, AC12).
/// Never touches personal directories, never follows junctions/symlinks, revalidates file identity before delete.
/// </summary>
public sealed class StorageCleanupService
{
    public TempScanSummary ScanEligibleTempFiles(IReadOnlyCollection<string>? customRoots = null, int maxEntries = 300)
    {
        var roots = customRoots is not null && customRoots.Count > 0
            ? customRoots.ToList()
            :
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE", "temp"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE", "temp"),
                Path.GetTempPath()
            ];

        var items = new List<TempCleanupCandidate>();
        long eligibleBytes = 0;
        int eligibleCount = 0;
        int skippedReparse = 0;
        int skippedInUse = 0;

        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            string category = root.Contains("IGNITE", StringComparison.OrdinalIgnoreCase)
                ? "Temporários do IGNITE"
                : root.Contains("NEXCORE", StringComparison.OrdinalIgnoreCase)
                    ? "Temporários legados (NEXCORE)"
                    : "Temporários do usuário (%TEMP%)";

            try
            {
                var rootInfo = new DirectoryInfo(root);
                if (rootInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    skippedReparse++;
                    continue;
                }

                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.TopDirectoryOnly))
                {
                    if (items.Count >= maxEntries) break;
                    try
                    {
                        var fi = new FileInfo(file);
                        bool isReparse = fi.Attributes.HasFlag(FileAttributes.ReparsePoint);
                        if (isReparse)
                        {
                            skippedReparse++;
                            items.Add(new TempCleanupCandidate(file, category, 0, fi.LastWriteTimeUtc, true, false, false, "Bloqueado (reparse point / symlink)"));
                            continue;
                        }

                        bool inUse = IsFileLocked(file);
                        if (inUse)
                        {
                            skippedInUse++;
                            items.Add(new TempCleanupCandidate(file, category, fi.Length, fi.LastWriteTimeUtc, false, true, false, "Ignorado (arquivo em uso)"));
                            continue;
                        }

                        eligibleCount++;
                        eligibleBytes += fi.Length;
                        items.Add(new TempCleanupCandidate(file, category, fi.Length, fi.LastWriteTimeUtc, false, false, true, "Elegível (requer confirmação)"));
                    }
                    catch { /* skip inaccessible entry */ }
                }
            }
            catch { /* skip inaccessible root */ }
        }

        return new TempScanSummary(items, eligibleBytes, eligibleCount, skippedReparse, skippedInUse, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Deletes only explicitly confirmed files contained inside allowedRoots, rejecting reparse points and TOCTOU identity changes (AC12).
    /// </summary>
    public SafeDeleteOutcome DeleteConfirmedFiles(
        IReadOnlyList<TempCleanupCandidate> confirmedItems,
        IReadOnlyCollection<string> allowedRoots)
    {
        ArgumentNullException.ThrowIfNull(confirmedItems);
        ArgumentNullException.ThrowIfNull(allowedRoots);

        int deleted = 0;
        long reclaimed = 0;
        int skipped = 0;
        var notes = new List<string>();

        foreach (var item in confirmedItems)
        {
            if (!item.IsEligible || item.IsReparsePoint)
            {
                skipped++;
                notes.Add($"Ignorado (não elegível): {Path.GetFileName(item.FullPath)}");
                continue;
            }

            if (!SafetyPolicy.IsSafeContainedPath(item.FullPath, allowedRoots))
            {
                skipped++;
                notes.Add($"Bloqueado (fora das raízes permitidas / traversal): {item.FullPath}");
                continue;
            }

            try
            {
                if (!File.Exists(item.FullPath))
                {
                    skipped++;
                    continue;
                }

                var fi = new FileInfo(item.FullPath);
                if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint) || HasReparsePointAncestor(fi, allowedRoots))
                {
                    skipped++;
                    notes.Add($"Bloqueado (reparse/junction detectado na revalidação): {fi.Name}");
                    continue;
                }

                // TOCTOU check: verify file length and timestamp have not changed since preview
                if (fi.Length != item.SizeBytes || Math.Abs((fi.LastWriteTimeUtc - item.LastWriteUtc.UtcDateTime).TotalSeconds) > 1.0)
                {
                    skipped++;
                    notes.Add($"Bloqueado (TOCTOU — arquivo modificado após a prévia): {fi.Name}");
                    continue;
                }

                long len = fi.Length;
                File.Delete(item.FullPath);
                deleted++;
                reclaimed += len;
            }
            catch (IOException)
            {
                skipped++;
                notes.Add($"Ignorado (em uso durante remoção): {Path.GetFileName(item.FullPath)}");
            }
            catch (Exception ex)
            {
                skipped++;
                notes.Add($"Falha controlada em {Path.GetFileName(item.FullPath)}: {ex.Message}");
            }
        }

        return new SafeDeleteOutcome(deleted, reclaimed, skipped, notes);
    }

    private static bool IsFileLocked(string path)
    {
        try
        {
            // Non-intrusive check: avoids blocking concurrent writers while detecting exclusively locked temp files
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch
        {
            return true;
        }
    }

    // H-04 fix: walk ALL ancestors up to drive root so junctions above allowedRoot cannot bypass containment
    private static bool HasReparsePointAncestor(FileInfo file, IReadOnlyCollection<string> allowedRoots)
    {
        _ = allowedRoots;
        var dir = file.Directory;
        while (dir is not null)
        {
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
            dir = dir.Parent;
        }
        return false;
    }
}
