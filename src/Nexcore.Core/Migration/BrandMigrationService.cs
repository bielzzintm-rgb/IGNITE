using System.Text.Json;

namespace Nexcore.Core.Migration;

public sealed record MigrationOutcome(
    bool LegacyDetected,
    bool MigratedNow,
    bool AlreadyMigrated,
    int FilesCopied,
    string SourceDirectory,
    string TargetDirectory,
    string Summary);

/// <summary>
/// Idempotent, non-destructive, reparse-hardened migration of local user data from legacy NEXCORE to IGNITE (AC59).
/// Copies settings, gaming profiles, and complete SQLite WAL triad (.db, -wal, -shm); leaves legacy folder intact for undo.
/// </summary>
public static class BrandMigrationService
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static string GetIgniteDataDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IGNITE");

    public static string GetLegacyNexcoreDataDirectory() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXCORE");

    public static MigrationOutcome EnsureMigrated(
        string? legacyRoot = null,
        string? igniteRoot = null,
        Action<string, string>? sqliteOnlineBackupHandler = null)
    {
        string src = legacyRoot ?? GetLegacyNexcoreDataDirectory();
        string dst = igniteRoot ?? GetIgniteDataDirectory();
        string markerPath = Path.Combine(dst, "migration_from_nexcore.json");

        Directory.CreateDirectory(dst);

        if (File.Exists(markerPath))
        {
            return new MigrationOutcome(Directory.Exists(src), false, true, 0, src, dst,
                "Dados locais já migrados anteriormente para IGNITE (idempotente).");
        }

        if (!Directory.Exists(src))
        {
            return new MigrationOutcome(false, false, false, 0, src, dst,
                "Nenhuma instalação anterior do NEXCORE detectada; diretório IGNITE inicializado.");
        }

        // Security (M-06): refuse to follow reparse points / junctions on source OR destination directories
        var srcDirInfo = new DirectoryInfo(src);
        var dstDirInfo = new DirectoryInfo(dst);
        if (srcDirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            (dstDirInfo.Exists && dstDirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            return new MigrationOutcome(true, false, false, 0, src, dst,
                "Migração ignorada por segurança: diretório legado ou destino é um reparse point / junction.");
        }

        int copied = 0;
        bool anyFailure = false;
        var copiedFiles = new List<string>();
        string[] jsonCandidates = ["settings.json", "gaming_profiles.json"];

        foreach (string rel in jsonCandidates)
        {
            string sFile = Path.Combine(src, rel);
            string dFile = Path.Combine(dst, rel);
            if (!File.Exists(sFile) || File.Exists(dFile)) continue;

            var fi = new FileInfo(sFile);
            if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                (fi.Directory?.Attributes.HasFlag(FileAttributes.ReparsePoint) == true))
            {
                continue;
            }

            string? dir = Path.GetDirectoryName(dFile);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = dFile + ".migrating";
            try
            {
                File.Copy(sFile, tmp, overwrite: true);
                File.Move(tmp, dFile, overwrite: true);
                copied++;
                copiedFiles.Add(rel);
            }
            catch
            {
                anyFailure = true;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* cleanup best-effort */ }
            }
        }

        // Consistent SQLite migration: prefer SQLite Online Backup API (AC97 / docs/01_AUDITORIA_DOSSIE.md)
        string legacyDbRel = Path.Combine("recovery", "nexcore_journal.db");
        string legacyDbSrc = Path.Combine(src, legacyDbRel);
        string targetDbDst = Path.Combine(dst, "recovery", "ignite_journal.db");
        if (File.Exists(legacyDbSrc) && !File.Exists(targetDbDst))
        {
            var fi = new FileInfo(legacyDbSrc);
            string dstRecDir = Path.GetDirectoryName(targetDbDst)!;
            bool dstRecReparse = Directory.Exists(dstRecDir) && new DirectoryInfo(dstRecDir).Attributes.HasFlag(FileAttributes.ReparsePoint);
            if (!dstRecReparse && !fi.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                fi.Directory?.Attributes.HasFlag(FileAttributes.ReparsePoint) != true)
            {
                Directory.CreateDirectory(dstRecDir);
                if (sqliteOnlineBackupHandler is not null)
                {
                    try
                    {
                        sqliteOnlineBackupHandler(legacyDbSrc, targetDbDst);
                        copied++;
                        copiedFiles.Add(legacyDbRel + " (sqlite-online-backup)");
                    }
                    catch
                    {
                        anyFailure = true;
                        try { if (File.Exists(targetDbDst)) File.Delete(targetDbDst); } catch { /* ignore */ }
                    }
                }
                else
                {
                    foreach (string rel in new[]
                    {
                        Path.Combine("recovery", "nexcore_journal.db"),
                        Path.Combine("recovery", "nexcore_journal.db-wal"),
                        Path.Combine("recovery", "nexcore_journal.db-shm")
                    })
                    {
                        string sFile = Path.Combine(src, rel);
                        string dFile = Path.Combine(dst, rel);
                        if (!File.Exists(sFile) || File.Exists(dFile)) continue;
                        var fInfo = new FileInfo(sFile);
                        if (fInfo.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                        string tmp = dFile + ".migrating";
                        try
                        {
                            File.Copy(sFile, tmp, overwrite: true);
                            File.Move(tmp, dFile, overwrite: true);
                            copied++;
                            copiedFiles.Add(rel);
                        }
                        catch
                        {
                            anyFailure = true;
                            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
                        }
                    }
                }
            }
        }

        // M-06 fix: never write completion marker if any file/SQLite backup failed, allowing clean retry next launch!
        if (anyFailure)
        {
            return new MigrationOutcome(true, false, false, copied, src, dst,
                $"Migração parcial ({copied} arquivo(s) copiado(s)); pendência será tentada novamente na próxima abertura.");
        }

        var marker = new
        {
            migratedUtc = DateTimeOffset.UtcNow,
            from = "NEXCORE",
            to = "IGNITE 4.0",
            usedSqliteOnlineBackup = sqliteOnlineBackupHandler is not null,
            copiedFiles,
            legacyPreservedForUndo = true
        };
        string markerTmp = markerPath + ".tmp";
        try
        {
            File.WriteAllText(markerTmp, JsonSerializer.Serialize(marker, IndentedJson));
            File.Move(markerTmp, markerPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(markerTmp)) File.Delete(markerTmp); } catch { /* ignore */ }
            throw;
        }

        return new MigrationOutcome(true, true, false, copied, src, dst,
            $"Migração concluída de NEXCORE para IGNITE ({copied} arquivo(s) copiado(s), incluindo SQLite WAL); dados originais preservados.");
    }
}
