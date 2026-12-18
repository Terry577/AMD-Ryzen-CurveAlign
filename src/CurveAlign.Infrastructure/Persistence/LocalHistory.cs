// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CurveAlign.Calculation.Engine;
using CurveAlign.Core.Domain;
using Microsoft.Data.Sqlite;

namespace CurveAlign.Infrastructure.Persistence;

/// <summary>Only the computation that owns the recovery journal may finalize it.</summary>
public sealed partial class LocalHistory : IDisposable
{
    private readonly SqliteConnection _database;
    private readonly CalculationStartRequest _request;
    private readonly string _environment;

    private static SqliteConnection Open()
    {
        LocalPaths.Prepare();
        var file = Path.Combine(LocalPaths.Root, "history.sqlite3");
        foreach (var suffix in new[] { "", "-journal", "-shm", "-wal" })
            MachineOnlyFileAcl.RejectReparsePoints(file + suffix);
        var database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Pooling = false,
            DefaultTimeout = 5,
        }.ToString());
        try
        {
            database.Open();
            using var command = database.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            var schemaVersion = (long)command.ExecuteScalar()!;
            if (schemaVersion > 2)
                throw new InvalidDataException("History database created by a newer version.");
            Run(database, null, "PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL; PRAGMA trusted_schema=OFF");
            if (schemaVersion == 2)
                return database;
            if (schemaVersion == 1)
            {
                var backupPath = file + $".v1-{Guid.NewGuid():N}.bak";
                using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = backupPath,
                    Pooling = false,
                }.ToString());
                backup.Open();
                database.BackupDatabase(backup);
                using var check = backup.CreateCommand();
                check.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(check.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
                    throw new InvalidDataException("The pre-upgrade snapshot failed its integrity check.");
            }
            using var migration = database.BeginTransaction();
            command.Transaction = migration;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS sessions(
                    id TEXT PRIMARY KEY, environment TEXT NOT NULL, topology TEXT NOT NULL,
                    started TEXT NOT NULL, finished TEXT, status TEXT NOT NULL, request TEXT NOT NULL,
                    result TEXT, curves TEXT, error TEXT, revision INTEGER NOT NULL DEFAULT 1,
                    last_state TEXT, terminal TEXT, restored TEXT);
                CREATE UNIQUE INDEX IF NOT EXISTS one_running ON sessions((1)) WHERE status='running';
                CREATE INDEX IF NOT EXISTS lookup ON sessions(environment,topology,status,finished);
                CREATE TABLE IF NOT EXISTS steps(
                    session TEXT REFERENCES sessions(id), sequence INTEGER NOT NULL, recorded TEXT NOT NULL,
                    decision TEXT NOT NULL, evidence TEXT NOT NULL, revision INTEGER NOT NULL,
                    PRIMARY KEY(session,sequence));
                CREATE TABLE IF NOT EXISTS profiles(
                    id TEXT PRIMARY KEY, environment TEXT NOT NULL, active INTEGER NOT NULL,
                    updated TEXT NOT NULL, profile TEXT NOT NULL);
                CREATE UNIQUE INDEX IF NOT EXISTS selected ON profiles(environment) WHERE active=1;
                """;
            command.ExecuteNonQuery();
            Run(database, migration, """
                CREATE TABLE IF NOT EXISTS provenance(
                    session TEXT PRIMARY KEY REFERENCES sessions(id) ON DELETE CASCADE,
                    algorithm TEXT NOT NULL, catalog TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS reference_sets(
                    digest TEXT PRIMARY KEY, model TEXT NOT NULL, fmax INTEGER NOT NULL,
                    imported TEXT NOT NULL, content BLOB NOT NULL);
                PRAGMA user_version=2;
                """);
            migration.Commit();
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    private static int Run(SqliteConnection database, SqliteTransaction? transaction, string sql,
        params object?[] values)
    {
        using var statement = database.CreateCommand();
        statement.Transaction = transaction;
        statement.CommandText = sql;
        for (var i = 0; i < values.Length; i++)
            statement.Parameters.AddWithValue("$" + i.ToString(CultureInfo.InvariantCulture), values[i] ?? DBNull.Value);
        return statement.ExecuteNonQuery();
    }

    private static string Timestamp(DateTimeOffset time) => time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public LocalHistory(CalculationStartRequest request, string environmentId, string topologyHash,
        DateTimeOffset startedAt)
    {
        ArgumentNullException.ThrowIfNull(request);
        LocalPaths.Prepare();
        RequireClear();
        _request = request;
        _environment = environmentId;
        _database = Open();
        try
        {
            using var transaction = _database.BeginTransaction();
            Run(_database, transaction,
                "INSERT INTO sessions(id,environment,topology,started,status,request) VALUES($0,$1,$2,$3,'running',$4)",
                request.SessionId, environmentId, topologyHash, Timestamp(startedAt), JsonSerializer.Serialize(request));
            Run(_database, transaction, "INSERT INTO provenance VALUES($0,$1,$2)",
                request.SessionId, CalculationAlgorithm.Version, StandardFmaxLookup.Revision);
            using (var journal = new FileStream(LocalPaths.Recovery, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(journal, new { request.SessionId, environmentId, topologyHash, startedAt, request.InitialHardware });
                journal.Flush(true);
            }
            transaction.Commit();
        }
        catch
        {
            _database.Dispose();
            throw;
        }
    }

    public void Append(EngineDecision decision, CalculationEvidence evidence, CalculationTransition next)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(next);
        using var transaction = _database.BeginTransaction();
        if (next.State.Revision != decision.Sequence + 1 || decision.Token != evidence.Token ||
            next.Decision.Sequence != next.State.Revision)
            throw new InvalidDataException("Invalid transition.");
        var command = JsonSerializer.Serialize(decision);
        var response = JsonSerializer.Serialize(evidence);
        using (var prior = _database.CreateCommand())
        {
            prior.Transaction = transaction;
            prior.CommandText = """
                SELECT decision,evidence FROM steps JOIN sessions ON sessions.id=steps.session
                WHERE session=$id AND sequence=$seq AND sessions.revision=steps.revision
                    AND status='running' AND last_state=$state
                """;
            prior.Parameters.AddWithValue("$id", _request.SessionId);
            prior.Parameters.AddWithValue("$seq", decision.Sequence);
            prior.Parameters.AddWithValue("$state", next.State.Payload);
            using var row = prior.ExecuteReader();
            if (row.Read() && row.GetString(0) == command && row.GetString(1) == response)
                return;
        }
        if (Run(_database, transaction, """
                UPDATE sessions SET revision=$0,last_state=$1,terminal=$2
                 WHERE id=$3 AND status='running' AND revision=$4
                """, next.State.Revision, next.State.Payload,
                next.Decision is CompleteDecision or AbortDecision ? JsonSerializer.Serialize(next.Decision) : null,
                _request.SessionId, decision.Sequence) != 1)
            throw new InvalidDataException("Out-of-order local measurement.");
        Run(_database, transaction, "INSERT INTO steps VALUES($0,$1,$2,$3,$4,$5)",
            _request.SessionId, decision.Sequence, Timestamp(DateTimeOffset.UtcNow),
            command, response, next.State.Revision);
        transaction.Commit();
    }

    public void Complete(CompleteDecision complete)
    {
        ArgumentNullException.ThrowIfNull(complete);
        var result = complete.Result;
        if (!string.Equals(result.SessionId, _request.SessionId, StringComparison.Ordinal))
            throw new InvalidDataException("Session mismatch.");
        var cpu = _request.Cpu;
        var now = DateTimeOffset.UtcNow;
        var curves = result.ResultCode is null ? MakeCurves(result, cpu, now) : null;
        using var transaction = _database.BeginTransaction();
        if (Run(_database, transaction,
            """
            UPDATE sessions SET finished=$0,status=$1,result=$2,curves=$3,last_state=NULL,restored=$5
                WHERE id=$4 AND status='running' AND revision=$6 AND terminal=$7
            """,
            Timestamp(now), result.ResultCode is null ? "complete" : "invalid",
            JsonSerializer.Serialize(result), curves is null ? null : JsonSerializer.Serialize(curves), result.SessionId,
            JsonSerializer.Serialize(new CalculationHardwareState(complete.RestoreOffsets, complete.RestoreFmaxMhz)),
            complete.Sequence, JsonSerializer.Serialize<EngineDecision>(complete)) != 1)
            throw new InvalidOperationException("Session is not running.");
        if (result.ResultCode is null)
        {
            var map = cpu.Cores.ToDictionary(c => c.PhysicalCoreId, c => c.CcdId);
            foreach (var item in result.Configurations.OrderBy(c => c.Source == "final_alignment"))
            {
                var profile = new AppliedConfiguration
                {
                    EnvironmentId = _environment,
                    CpuManufacturer = "AuthenticAMD",
                    CpuModel = cpu.Model,
                    PhysicalCoreCount = cpu.PhysicalCoreCount,
                    LogicalProcessorCount = cpu.LogicalProcessorCount,
                    CcdCount = cpu.CcdCount,
                    CoreToCcd = map,
                    Offsets = item.Offsets,
                    FmaxMhz = item.FmaxMhz,
                    ApplyFmax = true,
                    AlgorithmVersion = result.AlgorithmVersion,
                    TargetVoltagesByCcd = item.TargetMicrovoltsByCcd.ToDictionary(p => p.Key, p => p.Value / 1_000_000d),
                    SourceKind = item.Source,
                    SourceReportPath = "session:" + result.SessionId + "/" + item.ConfigurationId,
                    SourceCompletedAtUtc = now,
                    SavedAtUtc = now,
                    LocalConfigurationName = FormattableString.Invariant($"{item.Source} {item.FmaxMhz} MHz · {now:yyyy-MM-dd HH:mm} UTC"),
                };
                Save(_database, transaction, profile, true);
            }
        }
        transaction.Commit();
        File.Delete(LocalPaths.Recovery);
    }

    public void RecoveryFailed(Exception operation, Exception recovery)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(recovery);
        Run(_database, null, "UPDATE sessions SET error=$0 WHERE id=$1 AND status='running'",
            operation.GetType().Name + " / recovery: " + recovery.GetType().Name, _request.SessionId);
    }

    public void Abort(Exception error, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        var status = reason == "deadline" ? "timeout" : error is OperationCanceledException ? "cancelled" : "aborted";
        if (Run(_database, null, """
                UPDATE sessions SET finished=$0,status=$1,error=$2,restored=$3,last_state=NULL
                WHERE id=$4 AND status='running'
                """, Timestamp(DateTimeOffset.UtcNow), status, reason ?? error.GetType().Name,
                JsonSerializer.Serialize(_request.InitialHardware), _request.SessionId) != 1)
            throw new InvalidOperationException("Unexpected session state.");
        File.Delete(LocalPaths.Recovery);
    }

    public void Dispose() => _database.Dispose();

    public static string TopologyKey(CoreTopology topology, CoreCcdTopology ccd)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(ccd);
        var map = topology.PhysicalCoreIds.Order().Select(core =>
            new { core, ccd = ccd.PhysicalCoreToCcd[core], logical = topology.LogicalIdsFor(core).Order().ToArray() });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(map)));
    }

    private static List<AppliedConfiguration> Read(SqliteConnection database, SqliteTransaction? tx,
        string environment, Guid? id = null, bool activeOnly = false)
    {
        using var statement = database.CreateCommand();
        statement.Transaction = tx;
        statement.CommandText = "SELECT profile FROM profiles WHERE environment=$0 AND ($1 IS NULL OR id=$1) AND ($2=0 OR active=1) ORDER BY active DESC, updated DESC";
        statement.Parameters.AddWithValue("$0", environment);
        statement.Parameters.AddWithValue("$1", id is null ? DBNull.Value : id.Value.ToString("D"));
        statement.Parameters.AddWithValue("$2", activeOnly);
        using var cursor = statement.ExecuteReader();
        var profiles = new List<AppliedConfiguration>();
        while (cursor.Read())
        {
            var item = JsonSerializer.Deserialize<AppliedConfiguration>(cursor.GetString(0))
                ?? throw new InvalidDataException("Missing local profile.");
            profiles.Add(ApplicationConfigStore.Validate(item));
        }
        return profiles;
    }

    public static AppliedConfiguration? Active(string environment)
    {
        using var db = Open();
        return Read(db, null, environment, activeOnly: true).SingleOrDefault();
    }

    public static IReadOnlyList<AppliedConfiguration> Profiles(string environment)
    {
        using var db = Open();
        return Read(db, null, environment);
    }

    private static AppliedConfiguration Save(SqliteConnection db, SqliteTransaction tx, AppliedConfiguration profile, bool activate)
    {
        var updated = ApplicationConfigStore.Validate(profile with
        {
            LocalConfigurationId = profile.LocalConfigurationId ?? Guid.NewGuid(),
            LocalRevision = checked((profile.LocalRevision ?? 0) + 1),
            LocalConfigurationName = string.IsNullOrWhiteSpace(profile.LocalConfigurationName)
                ? FormattableString.Invariant($"CO · {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC")
                : profile.LocalConfigurationName.Trim(),
        });
        if (activate)
            Run(db, tx, "UPDATE profiles SET active=0 WHERE environment=$0 AND active=1", updated.EnvironmentId);
        Run(db, tx, """
            INSERT INTO profiles VALUES($0,$1,$2,$3,$4)
            ON CONFLICT(id) DO UPDATE SET profile=excluded.profile, updated=excluded.updated,
                active=MAX(active,excluded.active)
            """, updated.LocalConfigurationId!.Value.ToString("D"), updated.EnvironmentId, activate,
            Timestamp(DateTimeOffset.UtcNow), JsonSerializer.Serialize(updated));
        return updated;
    }

    public static AppliedConfiguration Activate(AppliedConfiguration requested)
    {
        ArgumentNullException.ThrowIfNull(requested);
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (requested.LocalConfigurationId is Guid id)
        {
            var saved = Read(db, tx, requested.EnvironmentId, id).SingleOrDefault();
            if (saved is null || saved.LocalRevision != requested.LocalRevision)
                throw new InvalidDataException("Configuration changed. Reload it before applying.");
            if (!saved.Offsets.OrderBy(p => p.Key).SequenceEqual(requested.Offsets.OrderBy(p => p.Key)) ||
                saved.FmaxMhz != requested.FmaxMhz || saved.ApplyFmax != requested.ApplyFmax)
                requested = requested with
                {
                    LocalConfigurationId = null, LocalRevision = null, LocalConfigurationName = "",
                    SourceKind = "manual", SourceReportPath = "", SourceCompletedAtUtc = null,
                    TargetVoltagesByCcd = new Dictionary<int, double>(),
                };
            else
                requested = requested with
                {
                    SourceKind = saved.SourceKind, SourceReportPath = saved.SourceReportPath,
                    SourceCompletedAtUtc = saved.SourceCompletedAtUtc, AlgorithmVersion = saved.AlgorithmVersion,
                };
        }
        var result = Save(db, tx, requested, true);
        tx.Commit();
        return result;
    }

    public static void Rename(string environment, Guid id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var db = Open();
        using var tx = db.BeginTransaction();
        var saved = Read(db, tx, environment, id).Single();
        Save(db, tx, saved with { LocalConfigurationName = name }, false);
        tx.Commit();
    }

    public static void Delete(string environment, Guid id)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        Run(db, tx, "DELETE FROM profiles WHERE environment=$0 AND id=$1", environment, id.ToString("D"));
        tx.Commit();
    }
}
