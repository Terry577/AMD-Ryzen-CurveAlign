// SPDX-License-Identifier: GPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CurveAlign.Calculation.Engine;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

public sealed record ReferenceCurve(int Version, string CpuModel, int StandardFmaxMhz,
    string Phase, DateTimeOffset CapturedAt, IReadOnlyList<int> CcdLayout, IReadOnlyList<SiliconQualityCurvePoint> Points);

public static class LocalExchange
{
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        MaxDepth = 32,
    };

    public static byte[] ReadBounded(string path, int maximumBytes)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length <= 0 || input.Length > maximumBytes)
            throw new InvalidDataException("The file is empty or too large.");
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        return bytes;
    }

    public static void Export<T>(string path, T record)
    {
        var target = Path.GetFullPath(path);
        var temporary = target + "." + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, record, Format);
                output.Flush(true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    public static SiliconQualityCurveSeries ReadReference(string path, SiliconQualityCurveResolution current)
    {
        var data = ParseReference(ReadBounded(path, 65536), current);
        return new SiliconQualityCurveSeries(data.Points);
    }

    internal static ReferenceCurve ParseReference(byte[] bytes, SiliconQualityCurveResolution current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var data = JsonSerializer.Deserialize<ReferenceCurve>(bytes, Format);
        if (data is not { Version: 1, Points.Count: CurveGrid.CurvePointCount } ||
            StandardFmaxLookup.NormalizeModel(data.CpuModel) != StandardFmaxLookup.NormalizeModel(current.CpuModel) ||
            data.StandardFmaxMhz != current.StandardFmaxMhz || data.Phase != CurveGrid.ZeroOffsetPhase ||
            data.CapturedAt == default || data.CcdLayout is null || current.CcdLayout is null ||
            !data.CcdLayout.SequenceEqual(current.CcdLayout) ||
            data.Points.Where((p, i) => p is null || p.FmaxMhz != current.FmaxStartMhz + i * CurveGrid.CurveStepMhz ||
                p.RepresentativeMicrovolts is < 500000 or > 2000000).Any())
            throw new InvalidDataException("Reference model, FMax grid or voltages do not match.");
        return data;
    }
}

public sealed partial class LocalHistory
{
    // Accept data only. Never follow embedded paths or restore settings or commands.
    public static AppliedConfiguration ReadReport(string path, AppliedConfiguration current) =>
        ReadReports(path, current)[0];

    public static IReadOnlyList<AppliedConfiguration> ReadReports(string path, AppliedConfiguration current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var bytes = LocalExchange.ReadBounded(path, 64 * 1024 * 1024);
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 48 });
        var root = document.RootElement;
        var cpu = root.GetProperty("cpu");
        var session = root.GetProperty("session");
        var candidate = root.TryGetProperty("format", out var format) && format.GetString() == "curvealign-candidate-v1";
        if ((!candidate && root.GetProperty("schema_version").GetInt32() != 2) ||
            root.GetProperty("application").GetProperty("name").GetString() != "CurveAlign" ||
            !string.Equals(cpu.GetProperty("manufacturer").GetString(), current.CpuManufacturer, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(cpu.GetProperty("model").GetString(), current.CpuModel, StringComparison.OrdinalIgnoreCase) ||
            cpu.GetProperty("physical_cores").GetInt32() != current.PhysicalCoreCount ||
            cpu.GetProperty("logical_processors").GetInt32() != current.LogicalProcessorCount ||
            cpu.GetProperty("ccd_count").GetInt32() != current.CcdCount ||
            (!candidate && (session.GetProperty("status").GetString() != "completed" ||
                session.GetProperty("user_stopped").GetBoolean())))
            throw new InvalidDataException("Expected a completed CurveAlign v2 report for the current CPU and topology.");
        var offsets = new Dictionary<int, int>();
        foreach (var result in root.GetProperty("results").EnumerateArray())
        {
            var core = result.GetProperty("physical_core_id").GetInt32();
            if (!current.CoreToCcd.TryGetValue(core, out var ccd) ||
                result.GetProperty("ccd_id").GetInt32() != ccd ||
                !offsets.TryAdd(core, result.GetProperty("offset").GetInt32()))
                throw new InvalidDataException("The report has an invalid CCD or core layout.");
        }
        if (offsets.Count != current.PhysicalCoreCount || offsets.Values.All(o => o == 0))
            throw new InvalidDataException("Incomplete or invalid all-zero alignment.");
        var frequency = session.GetProperty("test_fmax_mhz");
        int? fmax = candidate && frequency.ValueKind == JsonValueKind.Null ? null : frequency.GetInt32();
        if (!candidate && StandardFmaxLookup.Resolve(current.CpuModel).FmaxMhz != fmax)
            throw new InvalidDataException("The test FMax differs from the local catalog.");
        var finished = session.GetProperty("completed_at").GetDateTimeOffset();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var alignment = ApplicationConfigStore.Validate(current with
        {
            Offsets = offsets,
            SourceKind = candidate ? "imported_candidate" : "imported_alignment",
            SourceReportPath = "sha256:" + hash,
            SourceCompletedAtUtc = finished,
            FmaxMhz = fmax,
            ApplyFmax = false,
            LocalConfigurationId = null,
            LocalRevision = null,
            LocalConfigurationName = FormattableString.Invariant($"Import {finished.UtcDateTime:yyyy-MM-dd HH:mm} UTC · {hash[..8]}"),
        });
        var reports = new List<AppliedConfiguration> { alignment };
        if (candidate || !root.TryGetProperty("voltage_profiles", out var rows))
            return reports;
        // Early reports lack a round ID. Accept only unambiguous, complete, ordered CCD groups.
        var profiles = rows.EnumerateArray().ToArray();
        if (profiles.Length % current.CcdCount != 0)
            return reports;
        var staged = new List<AppliedConfiguration>();
        for (var i = 0; i < profiles.Length; i += current.CcdCount)
        {
            var target = new Dictionary<int, double>();
            var values = new Dictionary<int, int>();
            for (var ccd = 0; ccd < current.CcdCount; ccd++)
            {
                var row = profiles[i + ccd];
                var voltage = row.GetProperty("target_voltage_v").GetDouble();
                if (row.GetProperty("ccd_id").GetInt32() != ccd || row.GetProperty("is_default_profile").GetBoolean() ||
                    !double.IsFinite(voltage) || voltage is < 0.5 or > 2)
                    return reports;
                target.Add(ccd, voltage);
                foreach (var core in row.GetProperty("results").EnumerateArray())
                {
                    var id = core.GetProperty("physical_core_id").GetInt32();
                    if (!current.CoreToCcd.TryGetValue(id, out var die) || die != ccd ||
                        !values.TryAdd(id, core.GetProperty("offset").GetInt32()) ||
                        core.GetProperty("status").GetString() is not ("matched" or "nearest_match" or "limit_reached"))
                        return reports;
                }
            }
            if (values.Count != current.PhysicalCoreCount || values.Values.All(x => x == 0))
                return reports;
            var round = i / current.CcdCount + 1;
            staged.Add(ApplicationConfigStore.Validate(alignment with
            {
                Offsets = values,
                TargetVoltagesByCcd = target,
                SourceKind = "imported_limit",
                SourceReportPath = FormattableString.Invariant($"sha256:{hash}:limit:{round}"),
                LocalConfigurationName = FormattableString.Invariant($"Limit {round} · {hash[..8]}"),
            }));
        }
        reports.AddRange(staged);
        return reports;
    }

    public static AppliedConfiguration Import(AppliedConfiguration report) => ImportBatch([report])[0];

    public static IReadOnlyList<AppliedConfiguration> ImportBatch(IReadOnlyList<AppliedConfiguration> reports)
    {
        ArgumentNullException.ThrowIfNull(reports);
        if (reports.Count == 0)
            return [];
        var environment = reports[0].EnvironmentId;
        using var db = Open();
        using var tx = db.BeginTransaction();
        var saved = Read(db, tx, environment);
        var result = new List<AppliedConfiguration>();
        foreach (var report in reports)
        {
            if (report.SourceKind is not ("imported_alignment" or "imported_limit" or "imported_candidate") ||
                report.ApplyFmax || report.LocalConfigurationId is not null || report.EnvironmentId != environment ||
                !report.SourceReportPath.StartsWith("sha256:", StringComparison.Ordinal))
                throw new InvalidDataException("Unrecognized report.");
            var existing = saved.FirstOrDefault(p => p.SourceReportPath == report.SourceReportPath);
            if (existing is null)
            {
                existing = Save(db, tx, report, false);
                saved.Add(existing);
            }
            result.Add(existing);
        }
        tx.Commit();
        return result;
    }
}
