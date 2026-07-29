# `src/CurveAlign.Infrastructure/Cloud/TelemetryPayloadMapper.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void AddRankingBaselines(
        AlignmentSessionResult result,
        TelemetryCaptureContext context,
        List<TelemetryCoreMeasurement> destination,
        ref int sequence)
    {
        foreach (var baseline in result.RankingBaselines
                     .OrderBy(item => item.CompletedAtUtc))
        {
            destination.Add(CreateMeasured(
                baseline.CcdId,
                baseline.Measurement,
                "ranking_baseline",
                sequence++,
                null,
                result.TestFmaxMhz,
                true,
                context.Configuration.SampleIntervalMilliseconds));
        }
    }

    private static void AddZeroOffsetBaselines(
        AlignmentSessionResult result,
        TelemetryCaptureContext context,
        List<TelemetryCoreMeasurement> destination,
        ref int sequence)
    {
        foreach (var baseline in result.ZeroOffsetBaselines.OrderBy(item => item.CompletedAtUtc))
        {
            destination.Add(CreateMeasured(
                baseline.CcdId,
                baseline.Measurement,
                "baseline_zero",
                sequence++,
                null,
                result.TestFmaxMhz,
                true,
                context.Configuration.SampleIntervalMilliseconds));
        }
    }

    private static void AddAlignmentMeasurements(
        AlignmentSessionResult result,
        TelemetryCaptureContext context,
        List<TelemetryCoreMeasurement> destination,
        ref int sequence)
    {
        foreach (var coreResult in result.Results)
        {
            var selected = SelectMeasurement(
                coreResult.Measurements,
                coreResult.CalculatedOffset,
                coreResult.MeasuredVoltageV);
            foreach (var measurement in coreResult.Measurements)
            {
                var isSelected = ReferenceEquals(measurement, selected);
                var reusesRankingBaseline =
                    isSelected &&
                    result.RankingBaselines.Any(baseline =>
                        baseline.PhysicalCoreId == coreResult.PhysicalCoreId &&
                        baseline.Measurement.CapturedAtUtc ==
                        measurement.CapturedAtUtc &&
                        ReferenceEquals(
                            baseline.Measurement.Samples,
                            measurement.Samples));
                destination.Add(reusesRankingBaseline
                    ? CreateCarriedForward(
                        coreResult.CcdId,
                        coreResult.PhysicalCoreId,
                        "alignment_final",
                        sequence++,
                        null,
                        result.TestFmaxMhz,
                        measurement.Offset,
                        measurement.RepresentativeVoltageV,
                        measurement.ReferenceVoltageV,
                        measurement.CapturedAtUtc,
                        context.Configuration.SampleIntervalMilliseconds)
                    : CreateMeasured(
                        coreResult.CcdId,
                        measurement,
                        isSelected ? "alignment_final" : "alignment_candidate",
                        sequence++,
                        null,
                        result.TestFmaxMhz,
                        isSelected,
                        context.Configuration.SampleIntervalMilliseconds));
            }
        }
    }
```
