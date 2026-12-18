// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Text.Json;
using CurveAlign.Calculation.Engine;
using Microsoft.Data.Sqlite;

namespace CurveAlign.Infrastructure.Persistence;

public sealed record SessionSummary(string Id, DateTimeOffset Started, DateTimeOffset? Finished,
    string Model, string Mode, string Status, int Steps, string? Error, string? Algorithm, string? Catalog,
    int Checkpoints, int LinkedProfiles, int? RestoredFmaxMhz)
{
    public string LocalStart => Started.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}

public sealed record SessionStep(long Sequence, DateTimeOffset Recorded, EngineDecision Decision, CalculationEvidence Evidence);

public sealed record SessionArchive(int Schema, SessionSummary Session, CalculationStartRequest Request,
    CalculationResult? Result, CalculationHardwareState? Restored, IReadOnlyList<SessionStep> Steps);

public sealed partial class LocalHistory
{
    private const string SummarySql = """
        SELECT s.id,s.started,s.finished,json_extract(s.request,'$.Cpu.Model'),json_extract(s.request,'$.Mode'),
            s.status,(SELECT COUNT(*) FROM steps WHERE session=s.id),COALESCE(s.error,json_extract(s.result,'$.ResultCode')),p.algorithm,p.catalog,
            COALESCE(json_array_length(s.result,'$.ContributionCheckpoints'),0),
            (SELECT COUNT(*) FROM profiles WHERE json_extract(profile,'$.SourceReportPath') LIKE 'session:'||s.id||'/%'),
            json_extract(s.restored,'$.FmaxMhz')
        FROM sessions s LEFT JOIN provenance p ON p.session=s.id
        """;

    private static DateTimeOffset ReadInstant(SqliteDataReader row, int index) =>
        DateTimeOffset.ParseExact(row.GetString(index), "O", CultureInfo.InvariantCulture);

    private static SessionSummary Describe(SqliteDataReader row) => new(row.GetString(0),
        ReadInstant(row, 1), row.IsDBNull(2) ? null : ReadInstant(row, 2),
        row.GetString(3), row.GetString(4), row.GetString(5), row.GetInt32(6),
        row.IsDBNull(7) ? null : row.GetString(7), row.IsDBNull(8) ? null : row.GetString(8),
        row.IsDBNull(9) ? null : row.GetString(9), row.GetInt32(10), row.GetInt32(11),
        row.IsDBNull(12) ? null : row.GetInt32(12));

    public static IReadOnlyList<SessionSummary> ListSessions()
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = SummarySql + " ORDER BY s.started DESC,s.id";
        using var rows = command.ExecuteReader();
        var result = new List<SessionSummary>();
        while (rows.Read())
            result.Add(Describe(rows));
        return result;
    }

    // Only typed measurement data is exported. Private environment keys, database state
    // and file locations are excluded. This format is never used as an execution request.
    public static SessionArchive ReadSession(string id)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.Parameters.AddWithValue("$0", id);
        command.CommandText = SummarySql + " WHERE s.id=$0 AND s.status<>'running'";
        SessionSummary summary;
        using (var row = command.ExecuteReader())
            summary = row.Read() ? Describe(row) : throw new InvalidDataException("Session not available.");

        static T Parse<T>(SqliteDataReader row, int index) where T : class =>
            JsonSerializer.Deserialize<T>(row.GetString(index)) ?? throw new InvalidDataException("Missing session field.");

        command.CommandText = "SELECT request,result,restored,revision FROM sessions WHERE id=$0";
        CalculationStartRequest request;
        CalculationResult? result;
        CalculationHardwareState? restored;
        using (var row = command.ExecuteReader())
        {
            if (!row.Read() || row.GetInt64(3) != summary.Steps + 1L)
                throw new InvalidDataException("Missing session steps.");
            request = Parse<CalculationStartRequest>(row, 0);
            result = row.IsDBNull(1) ? null : Parse<CalculationResult>(row, 1);
            restored = row.IsDBNull(2) ? null : Parse<CalculationHardwareState>(row, 2);
        }
        if (request.SessionId != id || (result is not null && result.SessionId != id) ||
            (summary.Status == "complete" && (result is null || restored is null || result.ResultCode is not null)))
            throw new InvalidDataException("Inconsistent session result.");

        command.CommandText = "SELECT sequence,recorded,decision,evidence,revision FROM steps WHERE session=$0 ORDER BY sequence";
        var steps = new List<SessionStep>();
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                var step = new SessionStep(rows.GetInt64(0), ReadInstant(rows, 1),
                    Parse<EngineDecision>(rows, 2), Parse<CalculationEvidence>(rows, 3));
                if (step.Sequence != steps.Count + 1L || rows.GetInt64(4) != step.Sequence + 1 ||
                    step.Sequence != step.Decision.Sequence || step.Decision.Token != step.Evidence.Token ||
                    (step.Decision, step.Evidence) is not ((MeasureVoltageWindowDecision, VoltageWindowEvidence)
                        or (AwaitUserDecisionDecision, UserDecisionEvidence)))
                    throw new InvalidDataException("Inconsistent session step.");
                steps.Add(step);
            }
        }
        tx.Commit();
        return new SessionArchive(1, summary, request, result, restored, steps);
    }

    public static void DeleteSession(string id)
    {
        RequireClear();
        using var db = Open();
        using var tx = db.BeginTransaction();
        Run(db, tx, "DELETE FROM steps WHERE session=$0", id);
        if (Run(db, tx, "DELETE FROM sessions WHERE id=$0 AND status<>'running'", id) != 1)
            throw new InvalidOperationException("Session no longer available.");
        tx.Commit();
    }
}
