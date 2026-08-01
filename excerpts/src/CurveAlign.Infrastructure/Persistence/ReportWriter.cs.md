# `src/CurveAlign.Infrastructure/Persistence/ReportWriter.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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
```
