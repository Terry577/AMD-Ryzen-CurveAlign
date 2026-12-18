// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Text;
using System.Text.Json;
using CurveAlign.Core;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

public sealed record ReportPaths(
    string Json,
    string ResultsCsv,
    string CandidatesCsv,
    string SamplesCsv
    , string VoltageProfilesCsv
    );

public static class ReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    public static async Task<ReportPaths> WriteBundleAsync(
        AlignmentSessionResult session,
        string outputDirectory,
        IReadOnlyDictionary<string, object?>? configuration,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputDirectory);
        var paths = new ReportPaths(
            Path.Combine(outputDirectory, "result.json"),
            Path.Combine(outputDirectory, "results.csv"),
            Path.Combine(outputDirectory, "candidates.csv"),
            Path.Combine(outputDirectory, "samples.csv")
            , Path.Combine(outputDirectory, "voltage_profiles.csv")
            );

        var payload = SessionPayload(session, configuration);
        await File.WriteAllTextAsync(
            paths.Json,
            JsonSerializer.Serialize(payload, JsonOptions) + Environment.NewLine,
            new UTF8Encoding(false),
            cancellationToken);
        await WriteResultsCsvAsync(session, paths.ResultsCsv, cancellationToken);
        await WriteCandidatesCsvAsync(session, paths.CandidatesCsv, cancellationToken);
        await WriteSamplesCsvAsync(session, paths.SamplesCsv, cancellationToken);
        await WriteProfilesCsvAsync(session, paths.VoltageProfilesCsv, cancellationToken);
        return paths;
    }

    public static object SessionPayload(
        AlignmentSessionResult session,
        IReadOnlyDictionary<string, object?>? configuration = null)
    {
        var reference = session.Results.FirstOrDefault(
            result => result.PhysicalCoreId == session.ReferenceCoreId);
        return new
        {
            SchemaVersion = 2,
            Application = new
            {
                Name = ProductInfo.Name,
                Version = ProductInfo.Version,
            },
            Cpu = new
            {
                Manufacturer = session.Cpu.Manufacturer,
                Model = session.Cpu.Model,
                PhysicalCores = session.Cpu.PhysicalCoreCount,
                LogicalProcessors = session.Cpu.LogicalProcessorCount,
                SmtEnabled = session.Cpu.SmtEnabled,
                CcdCount = session.CcdCount,
            },
            Session = new
            {
                Id = session.SessionId,
                StartedAt = session.StartedAtUtc,
                CompletedAt = session.CompletedAtUtc,
                Status = session.Status,
                UserStopped = session.Status == "cancelled",
                // Keep the original schema-v2 member for older result readers.
                RestoredAllCoresToZero = session.RestoredToZero,
                RestoredOriginalHardwareState = session.RestoredOriginalHardwareState,
                InitialCoOffsets = session.InitialOffsets,
                RestoredCoOffsets = session.RestoredOffsets,
                // OriginalFmaxMhz is retained for schema-v2 readers. New
                // readers should use the explicit pre-run/restore fields.
                OriginalFmaxMhz = session.OriginalFmaxMhz,
                PreRunFmaxMhz = session.PreRunFmaxMhz,
                TestFmaxMhz = session.TestFmaxMhz,
                RestoreTargetFmaxMhz = session.RestoreTargetFmaxMhz,
                FmaxRestoreSource = session.FmaxRestoreSource,
                RestoredFmaxMhz = session.RestoredFmaxMhz,
                RestoredFmaxTarget = session.RestoredFmax,
                RestoredOriginalFmax = session.RestoredOriginalFmax,
                SensorId = session.SensorId,
                CoreRanking = session.CoreRanking,
                CcdRankings = session.CcdResults.Select(ccd => new
                {
                    ccd.CcdId,
                    ccd.CoreRanking,
                }),
            },
            Configuration = configuration ?? new Dictionary<string, object?>(),
            Reference = new
            {
                PhysicalCoreId = session.ReferenceCoreId,
                QualityRank = reference?.QualityRank,
                Offset = 0,
                VoltageV = double.IsFinite(session.ReferenceVoltageV)
                    ? session.ReferenceVoltageV
                    : (double?)null,
            },
            CcdReferences = session.CcdResults.Select(ccd => new
            {
                ccd.CcdId,
                PhysicalCoreId = ccd.ReferenceCoreId,
                ccd.ReferenceVoltageV,
            }),
            ZeroOffsetBaselines = session.ZeroOffsetBaselines.Select(baseline => new
            {
                baseline.CcdId,
                baseline.PhysicalCoreId,
                CompletedAt = baseline.CompletedAtUtc,
                Measurement = MeasurementPayload(baseline.Measurement),
            }),
            RankingBaselines = session.RankingBaselines.Select(baseline => new
            {
                baseline.CcdId,
                baseline.PhysicalCoreId,
                CompletedAt = baseline.CompletedAtUtc,
                Measurement = MeasurementPayload(baseline.Measurement),
            }),
            Results = session.Results.Select(ResultPayload),
            AlignedStartingProfiles = session.AlignedStartingProfiles.Select(ProfilePayload),
            VoltageProfiles = session.VoltageProfiles.Select(ProfilePayload),
            Disclaimer = "Fixed-light-load voltage-alignment suggestion only; not a stability " +
                         "certification. CurveAlign may temporarily change FMax for one session, " +
                         "does not change Boost Clock Override, and does not apply calculated offsets automatically.",
        };
    }

    private static object ResultPayload(CoreAlignmentResult result) => new
    {
        result.CcdId,
        result.PhysicalCoreId,
        result.LogicalCpuIds,
        result.QualityRank,
        Type = result.IsGoldCore ? "gold" : result.IsSilverCore ? "silver" : "normal",
        Offset = result.CalculatedOffset,
        result.MeasuredVoltageV,
        result.ReferenceVoltageV,
        result.VoltageDeltaV,
        result.Matched,
        Status = MatchStatusValues.ToWireValue(result.Status),
        Measurements = result.Measurements.Select(MeasurementPayload),
    };

    private static object ProfilePayload(VoltageProfileResult profile) => new
    {
        profile.CcdId,
        profile.TargetVoltageV,
        profile.IsDefaultProfile,
        CompletedAt = profile.CompletedAtUtc,
        Results = profile.Results.Select(result => new
        {
            result.PhysicalCoreId,
            result.Offset,
            result.MeasuredVoltageV,
            result.TargetVoltageV,
            result.VoltageDeltaV,
            Status = MatchStatusValues.ToWireValue(result.Status),
            Measurements = result.Measurements.Select(MeasurementPayload),
        }),
    };

    private static object MeasurementPayload(CandidateMeasurement measurement) => new
    {
        measurement.PhysicalCoreId,
        CandidateOffset = measurement.Offset,
        CapturedAt = measurement.CapturedAtUtc,
        measurement.RepresentativeVoltageV,
        measurement.ReferenceVoltageV,
        measurement.AbsoluteErrorV,
        Statistics = new
        {
            measurement.Statistics.SampleCount,
            measurement.Statistics.MinimumV,
            measurement.Statistics.MaximumV,
            measurement.Statistics.MeanV,
            measurement.Statistics.MedianV,
            measurement.Statistics.TrimmedMeanV,
            StddevV = measurement.Statistics.StandardDeviationV,
            AverageIntervalMs = measurement.Statistics.AverageIntervalMilliseconds,
            MaximumIntervalMs = measurement.Statistics.MaximumIntervalMilliseconds,
        },
        Samples = measurement.Samples.Select(sample => new
        {
            MonotonicNs = sample.MonotonicNanoseconds,
            WallTimeUtc = sample.WallTimeUtc,
            sample.VoltageV,
            sample.SensorId,
            sample.Provider,
            sample.Sequence,
            sample.UpdateSequence,
            sample.ValueChanged,
        }),
    };

    private static async Task WriteResultsCsvAsync(
        AlignmentSessionResult session,
        string path,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>
        {
            "ccd_id,physical_core_id,logical_cpu_ids,quality_rank,core_type,calculated_offset," +
            "reference_voltage_v,measured_voltage_v,voltage_delta_v,matched,status",
        };
        lines.AddRange(session.Results.Select(result => Csv(
            result.CcdId,
            result.PhysicalCoreId,
            string.Join(",", result.LogicalCpuIds),
            result.QualityRank,
            result.IsGoldCore ? "gold" : result.IsSilverCore ? "silver" : "normal",
            result.CalculatedOffset,
            Number(result.ReferenceVoltageV),
            Number(result.MeasuredVoltageV),
            Number(result.VoltageDeltaV),
            result.Matched.ToString().ToLowerInvariant(),
            MatchStatusValues.ToWireValue(result.Status))));
        await WriteLinesAsync(path, lines, cancellationToken);
    }

    private static async Task WriteCandidatesCsvAsync(
        AlignmentSessionResult session,
        string path,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>
        {
            "ccd_id,core_id,rank,candidate_offset,timestamp,sample_count,minimum_voltage_v," +
            "maximum_voltage_v,mean_voltage_v,median_voltage_v,trimmed_mean_voltage_v," +
            "stddev_voltage_v,average_interval_ms,maximum_interval_ms,absolute_error_v",
        };
        foreach (var result in session.Results)
            foreach (var measurement in result.Measurements)
                lines.Add(Csv(
                    result.CcdId,
                    result.PhysicalCoreId,
                    result.QualityRank,
                    measurement.Offset,
                    measurement.CapturedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                    measurement.Statistics.SampleCount,
                    Number(measurement.Statistics.MinimumV),
                    Number(measurement.Statistics.MaximumV),
                    Number(measurement.Statistics.MeanV),
                    Number(measurement.Statistics.MedianV),
                    Number(measurement.Statistics.TrimmedMeanV),
                    Number(measurement.Statistics.StandardDeviationV),
                    Number(measurement.Statistics.AverageIntervalMilliseconds),
                    Number(measurement.Statistics.MaximumIntervalMilliseconds),
                    Number(measurement.AbsoluteErrorV)));
        await WriteLinesAsync(path, lines, cancellationToken);
    }

    private static async Task WriteSamplesCsvAsync(
        AlignmentSessionResult session,
        string path,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>
        {
            "ccd_id,core_id,rank,candidate_offset,monotonic_ns,wall_time_utc,voltage_v,sensor_id,provider",
        };
        foreach (var result in session.Results)
            foreach (var measurement in result.Measurements)
                foreach (var sample in measurement.Samples)
                    lines.Add(Csv(
                        result.CcdId,
                        result.PhysicalCoreId,
                        result.QualityRank,
                        measurement.Offset,
                        sample.MonotonicNanoseconds,
                        sample.WallTimeUtc.ToString("O", CultureInfo.InvariantCulture),
                        Number(sample.VoltageV),
                        sample.SensorId,
                        sample.Provider));
        await WriteLinesAsync(path, lines, cancellationToken);
    }

    private static async Task WriteProfilesCsvAsync(
        AlignmentSessionResult session,
        string path,
        CancellationToken cancellationToken)
    {
        var lines = new List<string>
        {
            "ccd_id,target_voltage_v,is_default_profile,completed_at,physical_core_id,offset," +
            "measured_voltage_v,voltage_delta_v,status",
        };
        foreach (var profile in session.VoltageProfiles)
            foreach (var result in profile.Results)
                lines.Add(Csv(
                    profile.CcdId,
                    Number(profile.TargetVoltageV),
                    profile.IsDefaultProfile.ToString().ToLowerInvariant(),
                    profile.CompletedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                    result.PhysicalCoreId,
                    result.Offset,
                    result.MeasuredVoltageV is null ? "" : Number(result.MeasuredVoltageV.Value),
                    result.VoltageDeltaV is null ? "" : Number(result.VoltageDeltaV.Value),
                    MatchStatusValues.ToWireValue(result.Status)));
        await WriteLinesAsync(path, lines, cancellationToken);
    }

    private static string Number(double value) =>
        value.ToString("G17", CultureInfo.InvariantCulture);

    private static string Csv(params object?[] values) =>
        string.Join(",", values.Select(value =>
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            return text.IndexOfAny([',', '"', '\r', '\n']) >= 0
                ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
                : text;
        }));

    private static Task WriteLinesAsync(
        string path,
        IEnumerable<string> lines,
        CancellationToken cancellationToken) =>
        File.WriteAllTextAsync(
            path,
            string.Join(Environment.NewLine, lines) + Environment.NewLine,
            new UTF8Encoding(false),
            cancellationToken);
}
