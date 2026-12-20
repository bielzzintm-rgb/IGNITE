using Microsoft.Data.Sqlite;
using Nexcore.Core.Contracts;
using Nexcore.Core.Migration;

namespace Nexcore.Recovery;

/// <summary>
/// Persistent, crash-safe SQLite WAL journal &amp; snapshot store with SHA-256 integrity checks (AC18, AC26, AC46).
/// </summary>
public sealed class RecoveryJournalStore : IDisposable
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly object _sync = new();
    private bool _disposed;

    public RecoveryJournalStore(string? databasePath = null)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            string root = Path.Combine(BrandMigrationService.GetIgniteDataDirectory(), "recovery");
            Directory.CreateDirectory(root);
            _dbPath = Path.Combine(root, "ignite_journal.db");
            string migratedLegacyDb = Path.Combine(root, "nexcore_journal.db");
            if (!File.Exists(_dbPath) && File.Exists(migratedLegacyDb))
            {
                _dbPath = migratedLegacyDb;
            }
        }
        else
        {
            string? dir = Path.GetDirectoryName(databasePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            _dbPath = databasePath;
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private
        }.ToString();

        InitializeSchema();
    }

    public string DatabasePath => _dbPath;

    private void InitializeSchema()
    {
        lock (_sync)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = FULL;
                CREATE TABLE IF NOT EXISTS snapshots (
                    snapshot_id TEXT PRIMARY KEY,
                    correlation_id TEXT NOT NULL,
                    action_id TEXT NOT NULL,
                    scope TEXT NOT NULL,
                    user_sid TEXT,
                    provider_version TEXT NOT NULL,
                    existed_before INTEGER NOT NULL,
                    value_type TEXT NOT NULL,
                    previous_value TEXT,
                    applied_value TEXT,
                    rollback_kind TEXT NOT NULL,
                    created_utc_ms INTEGER NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS journal_entries (
                    seq_id INTEGER PRIMARY KEY AUTOINCREMENT,
                    correlation_id TEXT NOT NULL,
                    action_id TEXT NOT NULL,
                    state TEXT NOT NULL,
                    snapshot_id TEXT,
                    summary TEXT NOT NULL,
                    timestamp_utc_ms INTEGER NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_journal_corr ON journal_entries(correlation_id);
                CREATE TABLE IF NOT EXISTS action_ledger (
                    ledger_key TEXT PRIMARY KEY,
                    action_id TEXT NOT NULL,
                    scope TEXT NOT NULL,
                    target_key TEXT NOT NULL,
                    user_sid TEXT,
                    hardware_fingerprint TEXT NOT NULL,
                    capability_state TEXT NOT NULL,
                    plan_hash TEXT NOT NULL,
                    consent_utc_ms INTEGER NOT NULL,
                    before_value TEXT,
                    after_value TEXT,
                    durability TEXT NOT NULL,
                    lifecycle_state TEXT NOT NULL,
                    last_readback_utc_ms INTEGER NOT NULL,
                    owner TEXT NOT NULL,
                    last_known_good TEXT,
                    failure_count INTEGER NOT NULL,
                    snapshot_id TEXT,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_ledger_action ON action_ledger(action_id);
                CREATE TABLE IF NOT EXISTS quarantine_vault_records (
                    vault_id TEXT PRIMARY KEY,
                    scan_id TEXT NOT NULL,
                    engine_name TEXT NOT NULL,
                    engine_version TEXT NOT NULL,
                    db_version TEXT NOT NULL,
                    detection_name TEXT NOT NULL,
                    original_path TEXT NOT NULL,
                    original_sha256 TEXT NOT NULL,
                    original_size_bytes INTEGER NOT NULL,
                    vault_file_path TEXT NOT NULL,
                    vault_sha256 TEXT NOT NULL,
                    state TEXT NOT NULL,
                    created_utc_ms INTEGER NOT NULL,
                    updated_utc_ms INTEGER NOT NULL,
                    summary TEXT NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_quarantine_state ON quarantine_vault_records(state);
                CREATE TABLE IF NOT EXISTS maintenance_jobs (
                    job_id TEXT PRIMARY KEY,
                    job_kind TEXT NOT NULL,
                    action_id TEXT NOT NULL,
                    scope TEXT NOT NULL,
                    state TEXT NOT NULL,
                    progress_percent INTEGER,
                    started_utc_ms INTEGER NOT NULL,
                    updated_utc_ms INTEGER NOT NULL,
                    summary TEXT NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_mjobs_state ON maintenance_jobs(state);
                CREATE TABLE IF NOT EXISTS game_profiles (
                    profile_id TEXT PRIMARY KEY,
                    game_name TEXT NOT NULL,
                    source_platform TEXT NOT NULL,
                    executable_path TEXT NOT NULL,
                    executable_sha256 TEXT NOT NULL,
                    observe_fps INTEGER NOT NULL,
                    manage_bg_apps INTEGER NOT NULL,
                    target_priority TEXT NOT NULL,
                    game_plus_live INTEGER NOT NULL,
                    auto_activate INTEGER NOT NULL,
                    compatibility_state TEXT NOT NULL,
                    updated_utc_ms INTEGER NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS dns_change_history (
                    change_id TEXT PRIMARY KEY,
                    adapter_guid TEXT NOT NULL,
                    adapter_name TEXT NOT NULL,
                    family TEXT NOT NULL,
                    prev_was_dhcp INTEGER NOT NULL,
                    prev_ipv4 TEXT NOT NULL,
                    prev_ipv6 TEXT NOT NULL,
                    applied_servers TEXT NOT NULL,
                    preset_id TEXT NOT NULL,
                    state TEXT NOT NULL,
                    timestamp_utc_ms INTEGER NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_dns_adapter ON dns_change_history(adapter_guid);
                CREATE TABLE IF NOT EXISTS service_debloat_snapshots (
                    service_name TEXT PRIMARY KEY,
                    display_name TEXT NOT NULL,
                    prev_start_type INTEGER NOT NULL,
                    prev_delayed_auto INTEGER NOT NULL,
                    applied_start_type INTEGER NOT NULL,
                    applied_delayed_auto INTEGER NOT NULL,
                    os_build TEXT NOT NULL,
                    state TEXT NOT NULL,
                    updated_utc_ms INTEGER NOT NULL,
                    integrity_sha256 TEXT NOT NULL
                );
                """;
            cmd.ExecuteNonQuery();
        }
    }

    public void SaveSnapshot(RecoverySnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.VerifyIntegrity())
        {
            throw new InvalidOperationException("Refusing to persist snapshot with invalid integrity digest.");
        }

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO snapshots (
                    snapshot_id, correlation_id, action_id, scope, user_sid, provider_version,
                    existed_before, value_type, previous_value, applied_value, rollback_kind,
                    created_utc_ms, integrity_sha256
                ) VALUES (
                    $id, $corr, $act, $scope, $sid, $ver, $ex, $vt, $prev, $app, $rb, $ts, $hash
                );
                """;
            cmd.Parameters.AddWithValue("$id", snapshot.SnapshotId);
            cmd.Parameters.AddWithValue("$corr", snapshot.CorrelationId.ToString("D"));
            cmd.Parameters.AddWithValue("$act", snapshot.ActionId);
            cmd.Parameters.AddWithValue("$scope", snapshot.Scope);
            cmd.Parameters.AddWithValue("$sid", (object?)snapshot.UserSid ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ver", snapshot.ProviderVersion);
            cmd.Parameters.AddWithValue("$ex", snapshot.ExistedBefore ? 1 : 0);
            cmd.Parameters.AddWithValue("$vt", snapshot.ValueType);
            cmd.Parameters.AddWithValue("$prev", (object?)snapshot.PreviousValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$app", (object?)snapshot.AppliedValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$rb", snapshot.RollbackKind.ToString());
            cmd.Parameters.AddWithValue("$ts", snapshot.CreatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$hash", snapshot.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public JournalEntry AppendJournal(
        Guid correlationId,
        string actionId,
        OperationState state,
        string? snapshotId,
        string summary,
        DateTimeOffset? timestampUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actionId);
        var ts = timestampUtc ?? DateTimeOffset.UtcNow;
        string hash = JournalEntry.ComputeIntegrity(correlationId, actionId, state, snapshotId, summary ?? string.Empty, ts);

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO journal_entries (
                    correlation_id, action_id, state, snapshot_id, summary, timestamp_utc_ms, integrity_sha256
                ) VALUES (
                    $corr, $act, $state, $snap, $sum, $ts, $hash
                );
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$corr", correlationId.ToString("D"));
            cmd.Parameters.AddWithValue("$act", actionId);
            cmd.Parameters.AddWithValue("$state", state.ToString());
            cmd.Parameters.AddWithValue("$snap", (object?)snapshotId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sum", summary ?? string.Empty);
            cmd.Parameters.AddWithValue("$ts", ts.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$hash", hash);

            long seq = Convert.ToInt64(cmd.ExecuteScalar());
            tx.Commit();

            return new JournalEntry(seq, correlationId, actionId, state, snapshotId, summary ?? string.Empty, ts, hash);
        }
    }

    public IReadOnlyList<RecoverySnapshot> GetSnapshots(int limit = 200)
    {
        lock (_sync)
        {
            var results = new List<RecoverySnapshot>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT snapshot_id, correlation_id, action_id, scope, user_sid, provider_version,
                       existed_before, value_type, previous_value, applied_value, rollback_kind,
                       created_utc_ms, integrity_sha256
                FROM snapshots
                ORDER BY created_utc_ms DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new RecoverySnapshot(
                    reader.GetString(0),
                    Guid.Parse(reader.GetString(1)),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetString(5),
                    reader.GetInt32(6) != 0,
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    Enum.TryParse<RollbackKind>(reader.GetString(10), out var rk) ? rk : RollbackKind.None,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(11)),
                    reader.GetString(12)));
            }
            return results;
        }
    }

    // M-05 fix: direct parameterized WHERE query instead of truncating at 1,000 rows
    public RecoverySnapshot? GetLatestSnapshotByScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope)) return null;
        lock (_sync)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT snapshot_id, correlation_id, action_id, scope, user_sid, provider_version,
                       existed_before, value_type, previous_value, applied_value, rollback_kind,
                       created_utc_ms, integrity_sha256
                FROM snapshots
                WHERE scope = $scope
                ORDER BY created_utc_ms DESC
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$scope", scope);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new RecoverySnapshot(
                reader.GetString(0),
                Guid.Parse(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5),
                reader.GetInt32(6) != 0,
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                Enum.TryParse<RollbackKind>(reader.GetString(10), out var rk) ? rk : RollbackKind.None,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(11)),
                reader.GetString(12));
        }
    }

    public RecoverySnapshot? GetSnapshotById(string snapshotId)
    {
        if (string.IsNullOrWhiteSpace(snapshotId)) return null;
        lock (_sync)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT snapshot_id, correlation_id, action_id, scope, user_sid, provider_version,
                       existed_before, value_type, previous_value, applied_value, rollback_kind,
                       created_utc_ms, integrity_sha256
                FROM snapshots
                WHERE snapshot_id = $id
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$id", snapshotId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new RecoverySnapshot(
                reader.GetString(0),
                Guid.Parse(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5),
                reader.GetInt32(6) != 0,
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                Enum.TryParse<RollbackKind>(reader.GetString(10), out var rk) ? rk : RollbackKind.None,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(11)),
                reader.GetString(12));
        }
    }

    public IReadOnlyList<JournalEntry> GetJournalEntries(int limit = 500)
    {
        lock (_sync)
        {
            var results = new List<JournalEntry>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT seq_id, correlation_id, action_id, state, snapshot_id, summary, timestamp_utc_ms, integrity_sha256
                FROM journal_entries
                ORDER BY seq_id DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 5000));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new JournalEntry(
                    reader.GetInt64(0),
                    Guid.Parse(reader.GetString(1)),
                    reader.GetString(2),
                    Enum.TryParse<OperationState>(reader.GetString(3), out var st) ? st : OperationState.ManualRecovery,
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetString(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    reader.GetString(7)));
            }
            return results;
        }
    }

    /// <summary>
    /// Detects interrupted operations (Prepared/Applying/Verifying without terminal state) after crash or power loss.
    /// </summary>
    public IReadOnlyList<JournalEntry> GetInterruptedOperations()
    {
        var entries = GetJournalEntries(2000);
        var latestByCorrelation = entries
            .GroupBy(e => e.CorrelationId)
            .Select(g => g.OrderByDescending(x => x.SequenceId).First())
            .Where(e => e.State is OperationState.Prepared or OperationState.Applying or OperationState.Verifying or OperationState.RollbackPending)
            .ToList();
        return latestByCorrelation;
    }

    public IntegrityCheckReport CheckIntegrity()
    {
        try
        {
            lock (_sync)
            {
                using var conn = OpenConnection();
                using var pragma = conn.CreateCommand();
                pragma.CommandText = "PRAGMA quick_check;";
                string? quickCheck = pragma.ExecuteScalar()?.ToString();
                if (!string.Equals(quickCheck, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return new IntegrityCheckReport(false, 0, 0, 0, 0, 0, $"SQLite integrity failed: {quickCheck}");
                }
            }

            var snapshots = GetSnapshots(1000);
            int corruptedSnaps = snapshots.Count(s => !s.VerifyIntegrity());
            var entries = GetJournalEntries(5000);
            int corruptedEntries = entries.Count(e => !e.VerifyIntegrity());
            // H-12 & M-03 fix: verify action_ledger, quarantine_vault_records, and maintenance_jobs integrity rows
            var ledgerRows = GetLedgerEntries(1000);
            int corruptedLedger = ledgerRows.Count(l => !l.VerifyIntegrity());
            var vaultRows = GetQuarantineRecords(1000);
            int corruptedVault = vaultRows.Count(v => !v.VerifyIntegrity());
            var jobRows = GetMaintenanceJobs(500);
            int corruptedJobs = jobRows.Count(j => !j.VerifyIntegrity());
            var gameRows = GetGameProfiles();
            int corruptedGames = gameRows.Count(g => !g.VerifyIntegrity());
            var dnsRows = GetDnsChangeHistory(500);
            int corruptedDns = dnsRows.Count(d => !d.VerifyIntegrity());
            var svcRows = GetServiceDebloatSnapshots();
            int corruptedSvc = svcRows.Count(s => !s.VerifyIntegrity());
            int interrupted = GetInterruptedOperations().Count;

            int totalCorruptedExtra = corruptedLedger + corruptedVault + corruptedJobs + corruptedGames + corruptedDns + corruptedSvc;
            bool healthy = corruptedSnaps == 0 && corruptedEntries == 0 && totalCorruptedExtra == 0;
            string? err = totalCorruptedExtra > 0
                ? $"Integridade SHA-256 violada (ledger={corruptedLedger}, vault={corruptedVault}, jobs={corruptedJobs}, games={corruptedGames}, dns={corruptedDns}, svc={corruptedSvc})."
                : null;
            return new IntegrityCheckReport(healthy, snapshots.Count, corruptedSnaps, entries.Count, corruptedEntries + totalCorruptedExtra, interrupted, err);
        }
        catch (Exception ex)
        {
            return new IntegrityCheckReport(false, 0, 0, 0, 0, 0, ex.Message);
        }
    }

    public void UpsertLedgerEntry(ActionLedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!entry.VerifyIntegrity())
        {
            throw new InvalidOperationException("Refusing to persist ActionLedgerEntry with invalid integrity digest.");
        }

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO action_ledger (
                    ledger_key, action_id, scope, target_key, user_sid, hardware_fingerprint,
                    capability_state, plan_hash, consent_utc_ms, before_value, after_value,
                    durability, lifecycle_state, last_readback_utc_ms, owner, last_known_good,
                    failure_count, snapshot_id, integrity_sha256
                ) VALUES (
                    $key, $act, $scope, $target, $sid, $hw, $cap, $plan, $consent, $before, $after,
                    $dur, $life, $rb, $owner, $lkg, $fails, $snap, $hash
                )
                ON CONFLICT(ledger_key) DO UPDATE SET
                    user_sid = excluded.user_sid,
                    hardware_fingerprint = excluded.hardware_fingerprint,
                    capability_state = excluded.capability_state,
                    plan_hash = excluded.plan_hash,
                    consent_utc_ms = excluded.consent_utc_ms,
                    before_value = excluded.before_value,
                    after_value = excluded.after_value,
                    durability = excluded.durability,
                    lifecycle_state = excluded.lifecycle_state,
                    last_readback_utc_ms = excluded.last_readback_utc_ms,
                    owner = excluded.owner,
                    last_known_good = excluded.last_known_good,
                    failure_count = excluded.failure_count,
                    snapshot_id = excluded.snapshot_id,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$key", entry.LedgerKey);
            cmd.Parameters.AddWithValue("$act", entry.ActionId);
            cmd.Parameters.AddWithValue("$scope", entry.Scope);
            cmd.Parameters.AddWithValue("$target", entry.TargetKey);
            cmd.Parameters.AddWithValue("$sid", (object?)entry.UserSid ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hw", entry.HardwareFingerprint);
            cmd.Parameters.AddWithValue("$cap", entry.CapabilityState);
            cmd.Parameters.AddWithValue("$plan", entry.PlanHash);
            cmd.Parameters.AddWithValue("$consent", entry.ConsentUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$before", (object?)entry.BeforeValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$after", (object?)entry.AfterValue ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dur", entry.Durability.ToString());
            cmd.Parameters.AddWithValue("$life", entry.LifecycleState.ToString());
            cmd.Parameters.AddWithValue("$rb", entry.LastReadbackUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$owner", entry.Owner);
            cmd.Parameters.AddWithValue("$lkg", (object?)entry.LastKnownGood ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$fails", entry.FailureCount);
            cmd.Parameters.AddWithValue("$snap", (object?)entry.SnapshotId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hash", entry.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<ActionLedgerEntry> GetLedgerEntries(int limit = 200)
    {
        lock (_sync)
        {
            var results = new List<ActionLedgerEntry>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT ledger_key, action_id, scope, target_key, user_sid, hardware_fingerprint,
                       capability_state, plan_hash, consent_utc_ms, before_value, after_value,
                       durability, lifecycle_state, last_readback_utc_ms, owner, last_known_good,
                       failure_count, snapshot_id, integrity_sha256
                FROM action_ledger
                ORDER BY last_readback_utc_ms DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                results.Add(new ActionLedgerEntry(
                    r.GetString(0),
                    r.GetString(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4),
                    r.GetString(5),
                    r.GetString(6),
                    r.GetString(7),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(8)),
                    r.IsDBNull(9) ? null : r.GetString(9),
                    r.IsDBNull(10) ? null : r.GetString(10),
                    Enum.TryParse<ActionDurability>(r.GetString(11), out var dur) ? dur : ActionDurability.Volatile,
                    Enum.TryParse<ActionLifecycleState>(r.GetString(12), out var life) ? life : ActionLifecycleState.Available,
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(13)),
                    r.GetString(14),
                    r.IsDBNull(15) ? null : r.GetString(15),
                    r.GetInt32(16),
                    r.IsDBNull(17) ? null : r.GetString(17),
                    r.GetString(18)));
            }
            return results;
        }
    }

    // M-05 fix: direct parameterized WHERE query + atomic locked ReconcileReadback
    public ActionLedgerEntry? GetLedgerEntry(string ledgerKey)
    {
        if (string.IsNullOrWhiteSpace(ledgerKey)) return null;
        lock (_sync)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT ledger_key, action_id, scope, target_key, user_sid, hardware_fingerprint,
                       capability_state, plan_hash, consent_utc_ms, before_value, after_value,
                       durability, lifecycle_state, last_readback_utc_ms, owner, last_known_good,
                       failure_count, snapshot_id, integrity_sha256
                FROM action_ledger
                WHERE ledger_key = $key
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$key", ledgerKey);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new ActionLedgerEntry(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(8)),
                r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetString(10),
                Enum.TryParse<ActionDurability>(r.GetString(11), out var dur) ? dur : ActionDurability.Volatile,
                Enum.TryParse<ActionLifecycleState>(r.GetString(12), out var life) ? life : ActionLifecycleState.Available,
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(13)),
                r.GetString(14), r.IsDBNull(15) ? null : r.GetString(15), r.GetInt32(16),
                r.IsDBNull(17) ? null : r.GetString(17), r.GetString(18));
        }
    }

    public ActionLedgerEntry? ReconcileReadback(string ledgerKey, string? observedCurrentValue)
    {
        lock (_sync)
        {
            var existing = GetLedgerEntry(ledgerKey);
            if (existing is null) return null;

            bool matches = string.Equals(existing.AfterValue, observedCurrentValue, StringComparison.OrdinalIgnoreCase);
            var nextState = matches ? ActionLifecycleState.Persisted : ActionLifecycleState.Drifted;
            string? lkg = matches ? existing.AfterValue : existing.LastKnownGood;

            var updated = ActionLedgerEntry.Create(
                existing.ActionId, existing.Scope, existing.TargetKey, existing.UserSid,
                existing.HardwareFingerprint, existing.CapabilityState, existing.PlanHash,
                existing.ConsentUtc, existing.BeforeValue, existing.AfterValue, existing.Durability,
                nextState, existing.Owner, lkg, existing.FailureCount, existing.SnapshotId);

            UpsertLedgerEntry(updated);
            return updated;
        }
    }

    /// <summary>
    /// Creates a consistent crash-safe copy of the active WAL database using the official SQLite Online Backup API (AC97).
    /// </summary>
    public void BackupDatabaseTo(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        string? dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tempDst = destinationPath + ".backingup";
        lock (_sync)
        {
            try
            {
                if (File.Exists(tempDst)) File.Delete(tempDst);
                using var source = OpenConnection();
                string dstConnStr = new SqliteConnectionStringBuilder
                {
                    DataSource = tempDst,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Cache = SqliteCacheMode.Private
                }.ToString();
                using (var dest = new SqliteConnection(dstConnStr))
                {
                    dest.Open();
                    source.BackupDatabase(dest);
                }
                SqliteConnection.ClearAllPools();
                File.Move(tempDst, destinationPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempDst)) File.Delete(tempDst); } catch { /* ignore */ }
                throw;
            }
        }
    }

    /// <summary>
    /// Static consistent SQLite Online Backup helper for legacy DB migration without copying raw WAL files.
    /// </summary>
    public static void BackupSqliteDatabase(string sourceDbPath, string destinationDbPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDbPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDbPath);
        if (!File.Exists(sourceDbPath))
        {
            throw new FileNotFoundException("Source SQLite database not found.", sourceDbPath);
        }

        string? dir = Path.GetDirectoryName(destinationDbPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tempDst = destinationDbPath + ".migrating";
        try
        {
            if (File.Exists(tempDst)) File.Delete(tempDst);
            // M-05 fix: open ReadWrite so SQLite can recover crashed WAL without -shm cleanly
            string srcStr = new SqliteConnectionStringBuilder
            {
                DataSource = sourceDbPath,
                Mode = SqliteOpenMode.ReadWrite,
                Cache = SqliteCacheMode.Private
            }.ToString();
            string dstStr = new SqliteConnectionStringBuilder
            {
                DataSource = tempDst,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private
            }.ToString();

            using (var src = new SqliteConnection(srcStr))
            using (var dst = new SqliteConnection(dstStr))
            {
                src.Open();
                dst.Open();
                src.BackupDatabase(dst);
            }
            SqliteConnection.ClearAllPools();
            File.Move(tempDst, destinationDbPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tempDst)) File.Delete(tempDst); } catch { /* ignore */ }
            throw;
        }
    }

    public int PruneOlderThan(int retentionDays)
    {
        int clampedDays = Math.Clamp(retentionDays, 1, 365);
        long cutoffMs = DateTimeOffset.UtcNow.AddDays(-clampedDays).ToUnixTimeMilliseconds();

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            // M-05 fix: never prune snapshots still referenced by active action_ledger entries
            cmd.CommandText = """
                DELETE FROM journal_entries WHERE timestamp_utc_ms < $cutoff;
                DELETE FROM snapshots
                 WHERE created_utc_ms < $cutoff
                   AND snapshot_id NOT IN (SELECT snapshot_id FROM action_ledger WHERE snapshot_id IS NOT NULL);
                """;
            cmd.Parameters.AddWithValue("$cutoff", cutoffMs);
            int affected = cmd.ExecuteNonQuery();
            tx.Commit();
            return affected;
        }
    }

    public void UpsertQuarantineRecord(QuarantineVaultRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!record.VerifyIntegrity())
        {
            throw new InvalidOperationException("Refusing to persist QuarantineVaultRecord with invalid integrity digest.");
        }

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO quarantine_vault_records (
                    vault_id, scan_id, engine_name, engine_version, db_version, detection_name,
                    original_path, original_sha256, original_size_bytes, vault_file_path, vault_sha256,
                    state, created_utc_ms, updated_utc_ms, summary, integrity_sha256
                ) VALUES (
                    $vid, $sid, $eng, $ever, $dbv, $det, $opath, $osha, $osize, $vpath, $vsha, $st, $cts, $uts, $sum, $hash
                )
                ON CONFLICT(vault_id) DO UPDATE SET
                    vault_file_path = excluded.vault_file_path,
                    vault_sha256 = excluded.vault_sha256,
                    state = excluded.state,
                    updated_utc_ms = excluded.updated_utc_ms,
                    summary = excluded.summary,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$vid", record.VaultId);
            cmd.Parameters.AddWithValue("$sid", record.ScanId);
            cmd.Parameters.AddWithValue("$eng", record.EngineName);
            cmd.Parameters.AddWithValue("$ever", record.EngineVersion);
            cmd.Parameters.AddWithValue("$dbv", record.DbVersion);
            cmd.Parameters.AddWithValue("$det", record.DetectionName);
            cmd.Parameters.AddWithValue("$opath", record.OriginalPath);
            cmd.Parameters.AddWithValue("$osha", record.OriginalSha256);
            cmd.Parameters.AddWithValue("$osize", record.OriginalSizeBytes);
            cmd.Parameters.AddWithValue("$vpath", record.VaultFilePath);
            cmd.Parameters.AddWithValue("$vsha", record.VaultSha256);
            cmd.Parameters.AddWithValue("$st", record.State.ToString());
            cmd.Parameters.AddWithValue("$cts", record.CreatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$uts", record.UpdatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$sum", record.Summary);
            cmd.Parameters.AddWithValue("$hash", record.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<QuarantineVaultRecord> GetQuarantineRecords(int limit = 200)
    {
        lock (_sync)
        {
            var results = new List<QuarantineVaultRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT vault_id, scan_id, engine_name, engine_version, db_version, detection_name,
                       original_path, original_sha256, original_size_bytes, vault_file_path, vault_sha256,
                       state, created_utc_ms, updated_utc_ms, summary, integrity_sha256
                FROM quarantine_vault_records
                ORDER BY updated_utc_ms DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new QuarantineVaultRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetInt64(8),
                    reader.GetString(9),
                    reader.GetString(10),
                    Enum.TryParse<QuarantineTransactionState>(reader.GetString(11), out var qst) ? qst : QuarantineTransactionState.Inconclusive,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(12)),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(13)),
                    reader.GetString(14),
                    reader.GetString(15)));
            }
            return results;
        }
    }

    public QuarantineVaultRecord? GetQuarantineRecordById(string vaultId)
    {
        if (string.IsNullOrWhiteSpace(vaultId)) return null;
        lock (_sync)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT vault_id, scan_id, engine_name, engine_version, db_version, detection_name,
                       original_path, original_sha256, original_size_bytes, vault_file_path, vault_sha256,
                       state, created_utc_ms, updated_utc_ms, summary, integrity_sha256
                FROM quarantine_vault_records
                WHERE vault_id = $vid
                LIMIT 1;
                """;
            cmd.Parameters.AddWithValue("$vid", vaultId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new QuarantineVaultRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetString(7),
                reader.GetInt64(8),
                reader.GetString(9),
                reader.GetString(10),
                Enum.TryParse<QuarantineTransactionState>(reader.GetString(11), out var qst) ? qst : QuarantineTransactionState.Inconclusive,
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(12)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(13)),
                reader.GetString(14),
                reader.GetString(15));
        }
    }

    public void UpsertMaintenanceJob(MaintenanceJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!job.VerifyIntegrity())
        {
            throw new InvalidOperationException("Refusing to persist MaintenanceJobRecord with invalid integrity digest.");
        }

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO maintenance_jobs (
                    job_id, job_kind, action_id, scope, state, progress_percent,
                    started_utc_ms, updated_utc_ms, summary, integrity_sha256
                ) VALUES (
                    $jid, $kind, $act, $scope, $st, $prog, $sts, $uts, $sum, $hash
                )
                ON CONFLICT(job_id) DO UPDATE SET
                    state = excluded.state,
                    progress_percent = excluded.progress_percent,
                    updated_utc_ms = excluded.updated_utc_ms,
                    summary = excluded.summary,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$jid", job.JobId);
            cmd.Parameters.AddWithValue("$kind", job.JobKind);
            cmd.Parameters.AddWithValue("$act", job.ActionId);
            cmd.Parameters.AddWithValue("$scope", job.Scope);
            cmd.Parameters.AddWithValue("$st", job.State.ToString());
            cmd.Parameters.AddWithValue("$prog", job.ProgressPercent.HasValue ? job.ProgressPercent.Value : DBNull.Value);
            cmd.Parameters.AddWithValue("$sts", job.StartedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$uts", job.UpdatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$sum", job.Summary);
            cmd.Parameters.AddWithValue("$hash", job.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<MaintenanceJobRecord> GetMaintenanceJobs(int limit = 100)
    {
        lock (_sync)
        {
            var results = new List<MaintenanceJobRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT job_id, job_kind, action_id, scope, state, progress_percent,
                       started_utc_ms, updated_utc_ms, summary, integrity_sha256
                FROM maintenance_jobs
                ORDER BY updated_utc_ms DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new MaintenanceJobRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    Enum.TryParse<MaintenanceJobState>(reader.GetString(4), out var st) ? st : MaintenanceJobState.Inconclusive,
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)),
                    reader.GetString(8),
                    reader.GetString(9)));
            }
            return results;
        }
    }

    /// <summary>
    /// Detects heavy maintenance jobs left in Running/Queued/CancellationRequested after an unexpected crash or reboot (M-03 SQL filter, AC127).
    /// </summary>
    public IReadOnlyList<MaintenanceJobRecord> GetInterruptedMaintenanceJobs()
    {
        lock (_sync)
        {
            var results = new List<MaintenanceJobRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT job_id, job_kind, action_id, scope, state, progress_percent,
                       started_utc_ms, updated_utc_ms, summary, integrity_sha256
                FROM maintenance_jobs
                WHERE state IN ('Running', 'Queued', 'CancellationRequested')
                ORDER BY updated_utc_ms DESC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new MaintenanceJobRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    Enum.TryParse<MaintenanceJobState>(reader.GetString(4), out var st) ? st : MaintenanceJobState.Inconclusive,
                    reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)),
                    reader.GetString(8),
                    reader.GetString(9)));
            }
            return results;
        }
    }

    // =========================================================================
    // IGNITE 5.5 Tables: game_profiles, dns_change_history, service_debloat_snapshots
    // =========================================================================

    public void UpsertGameProfile(GameProfileRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!record.VerifyIntegrity())
            throw new InvalidOperationException("Refusing to persist GameProfileRecord with invalid integrity digest.");

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO game_profiles (
                    profile_id, game_name, source_platform, executable_path, executable_sha256,
                    observe_fps, manage_bg_apps, target_priority, game_plus_live, auto_activate,
                    compatibility_state, updated_utc_ms, integrity_sha256
                ) VALUES (
                    $id, $name, $plat, $exe, $sha, $fps, $bg, $prio, $live, $auto, $compat, $ts, $hash
                )
                ON CONFLICT(profile_id) DO UPDATE SET
                    game_name = excluded.game_name,
                    executable_path = excluded.executable_path,
                    executable_sha256 = excluded.executable_sha256,
                    observe_fps = excluded.observe_fps,
                    manage_bg_apps = excluded.manage_bg_apps,
                    target_priority = excluded.target_priority,
                    game_plus_live = excluded.game_plus_live,
                    auto_activate = excluded.auto_activate,
                    compatibility_state = excluded.compatibility_state,
                    updated_utc_ms = excluded.updated_utc_ms,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$id", record.ProfileId);
            cmd.Parameters.AddWithValue("$name", record.GameName);
            cmd.Parameters.AddWithValue("$plat", record.SourcePlatform);
            cmd.Parameters.AddWithValue("$exe", record.ExecutablePath);
            cmd.Parameters.AddWithValue("$sha", record.ExecutableSha256);
            cmd.Parameters.AddWithValue("$fps", record.ObserveFps ? 1 : 0);
            cmd.Parameters.AddWithValue("$bg", record.ManageBackgroundApps ? 1 : 0);
            cmd.Parameters.AddWithValue("$prio", record.TargetPriority);
            cmd.Parameters.AddWithValue("$live", record.GamePlusLiveMode ? 1 : 0);
            cmd.Parameters.AddWithValue("$auto", record.AutoActivateOptIn ? 1 : 0);
            cmd.Parameters.AddWithValue("$compat", record.CompatibilityState);
            cmd.Parameters.AddWithValue("$ts", record.UpdatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$hash", record.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<GameProfileRecord> GetGameProfiles()
    {
        lock (_sync)
        {
            var results = new List<GameProfileRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT profile_id, game_name, source_platform, executable_path, executable_sha256,
                       observe_fps, manage_bg_apps, target_priority, game_plus_live, auto_activate,
                       compatibility_state, updated_utc_ms, integrity_sha256
                FROM game_profiles
                ORDER BY game_name ASC;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                results.Add(new GameProfileRecord(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                    r.GetInt32(5) != 0, r.GetInt32(6) != 0, r.GetString(7), r.GetInt32(8) != 0, r.GetInt32(9) != 0,
                    r.GetString(10), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(11)), r.GetString(12)));
            }
            return results;
        }
    }

    public void UpsertDnsChangeRecord(DnsChangeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!record.VerifyIntegrity())
            throw new InvalidOperationException("Refusing to persist DnsChangeRecord with invalid integrity digest.");

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO dns_change_history (
                    change_id, adapter_guid, adapter_name, family, prev_was_dhcp,
                    prev_ipv4, prev_ipv6, applied_servers, preset_id, state,
                    timestamp_utc_ms, integrity_sha256
                ) VALUES (
                    $id, $guid, $name, $fam, $dhcp, $v4, $v6, $app, $preset, $st, $ts, $hash
                )
                ON CONFLICT(change_id) DO UPDATE SET
                    state = excluded.state,
                    timestamp_utc_ms = excluded.timestamp_utc_ms,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$id", record.ChangeId);
            cmd.Parameters.AddWithValue("$guid", record.AdapterGuid);
            cmd.Parameters.AddWithValue("$name", record.AdapterName);
            cmd.Parameters.AddWithValue("$fam", record.Family);
            cmd.Parameters.AddWithValue("$dhcp", record.PreviousWasDhcp ? 1 : 0);
            cmd.Parameters.AddWithValue("$v4", record.PreviousIpv4Servers);
            cmd.Parameters.AddWithValue("$v6", record.PreviousIpv6Servers);
            cmd.Parameters.AddWithValue("$app", record.AppliedServers);
            cmd.Parameters.AddWithValue("$preset", record.PresetId);
            cmd.Parameters.AddWithValue("$st", record.State);
            cmd.Parameters.AddWithValue("$ts", record.TimestampUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$hash", record.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<DnsChangeRecord> GetDnsChangeHistory(int limit = 100)
    {
        lock (_sync)
        {
            var results = new List<DnsChangeRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT change_id, adapter_guid, adapter_name, family, prev_was_dhcp,
                       prev_ipv4, prev_ipv6, applied_servers, preset_id, state,
                       timestamp_utc_ms, integrity_sha256
                FROM dns_change_history
                ORDER BY timestamp_utc_ms DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                results.Add(new DnsChangeRecord(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4) != 0,
                    r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(10)), r.GetString(11)));
            }
            return results;
        }
    }

    public void UpsertServiceDebloatSnapshot(ServiceDebloatSnapshotRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!record.VerifyIntegrity())
            throw new InvalidOperationException("Refusing to persist ServiceDebloatSnapshotRecord with invalid integrity digest.");

        lock (_sync)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO service_debloat_snapshots (
                    service_name, display_name, prev_start_type, prev_delayed_auto,
                    applied_start_type, applied_delayed_auto, os_build, state,
                    updated_utc_ms, integrity_sha256
                ) VALUES (
                    $name, $disp, $pstart, $pdel, $astart, $adel, $build, $st, $ts, $hash
                )
                ON CONFLICT(service_name) DO UPDATE SET
                    display_name = excluded.display_name,
                    prev_start_type = excluded.prev_start_type,
                    prev_delayed_auto = excluded.prev_delayed_auto,
                    applied_start_type = excluded.applied_start_type,
                    applied_delayed_auto = excluded.applied_delayed_auto,
                    os_build = excluded.os_build,
                    state = excluded.state,
                    updated_utc_ms = excluded.updated_utc_ms,
                    integrity_sha256 = excluded.integrity_sha256;
                """;
            cmd.Parameters.AddWithValue("$name", record.ServiceName);
            cmd.Parameters.AddWithValue("$disp", record.DisplayName);
            cmd.Parameters.AddWithValue("$pstart", record.PreviousStartType);
            cmd.Parameters.AddWithValue("$pdel", record.PreviousDelayedAutoStart ? 1 : 0);
            cmd.Parameters.AddWithValue("$astart", record.AppliedStartType);
            cmd.Parameters.AddWithValue("$adel", record.AppliedDelayedAutoStart ? 1 : 0);
            cmd.Parameters.AddWithValue("$build", record.OsBuild);
            cmd.Parameters.AddWithValue("$st", record.State);
            cmd.Parameters.AddWithValue("$ts", record.UpdatedUtc.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$hash", record.IntegritySha256);
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public IReadOnlyList<ServiceDebloatSnapshotRecord> GetServiceDebloatSnapshots()
    {
        lock (_sync)
        {
            var results = new List<ServiceDebloatSnapshotRecord>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT service_name, display_name, prev_start_type, prev_delayed_auto,
                       applied_start_type, applied_delayed_auto, os_build, state,
                       updated_utc_ms, integrity_sha256
                FROM service_debloat_snapshots
                ORDER BY updated_utc_ms DESC;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                results.Add(new ServiceDebloatSnapshotRecord(
                    r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3) != 0,
                    r.GetInt32(4), r.GetInt32(5) != 0, r.GetString(6), r.GetString(7),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(8)), r.GetString(9)));
            }
            return results;
        }
    }

    private SqliteConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        return conn;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SqliteConnection.ClearAllPools();
    }
}
