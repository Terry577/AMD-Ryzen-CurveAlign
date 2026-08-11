# `src/CurveAlign.Cloud.Api/Infrastructure/DeviceTuningCurveRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private DeviceTuningCurveSet? TryCreateCurveSet(
        CandidateRow row,
        string expectedCpuModelKey,
        int standardFmaxMhz,
        int expectedCcdCount,
        int expectedCoreCount,
        IReadOnlyList<int> expectedFmaxValues)
    {
        try
        {
            var request = JsonSerializer.Deserialize<CalculationStartRequest>(
                row.EngineRequestJson,
                jsonOptions);
            var hardware = JsonSerializer.Deserialize<HardwareSnapshot>(
                row.HardwareJson,
                jsonOptions);
            var result = JsonSerializer.Deserialize<CalculationResult>(
                row.ResultJson,
                jsonOptions);
            if (request?.Cpu is null || request.InitialHardware is null ||
                request.Settings is null || hardware is null || result is null ||
                !MatchesIdentity(
                    row,
                    request,
                    hardware,
                    result,
                    expectedCpuModelKey,
                    standardFmaxMhz,
                    expectedCcdCount,
                    expectedCoreCount) ||
                !SiliconQualityCurveRepository.TryCreateCoreCcdMap(
                    request.Cpu,
                    hardware,
                    expectedCcdCount,
                    expectedCoreCount,
                    out var coreCcdMap) ||
                result.ContributionCheckpoints is null ||
                result.ContributionCheckpoints.Any(checkpoint =>
                    checkpoint is null))
            {
                return null;
            }

            if (request.ContributionFmaxSweepMhz is { } requestedSweep &&
                !requestedSweep.SequenceEqual(expectedFmaxValues))
            {
                return null;
            }

            if (!TryBuildSeries(
                    result.ContributionCheckpoints,
                    "zero_offset",
                    0,
                    coreCcdMap,
                    expectedFmaxValues,
                    expectedCcdCount,
                    expectedCoreCount,
                    out var zeroOffset) ||
                !TryBuildSeries(
                    result.ContributionCheckpoints,
                    "aligned",
                    0,
                    coreCcdMap,
                    expectedFmaxValues,
                    expectedCcdCount,
                    expectedCoreCount,
                    out var aligned) ||
                !TryBuildSeries(
                    result.ContributionCheckpoints,
                    "aligned_minus_8",
                    -8,
                    coreCcdMap,
                    expectedFmaxValues,
                    expectedCcdCount,
                    expectedCoreCount,
                    out var alignedMinus8) ||
                zeroOffset.Offsets.Any(offset => offset.Offset != 0))
            {
                return null;
            }

            var alignedOffsets = aligned.Offsets.ToDictionary(
                offset => offset.CoreIndex,
                offset => offset.Offset);
            if (!alignedMinus8.Offsets.All(offset =>
                    alignedOffsets.TryGetValue(
                        offset.CoreIndex,
                        out var alignedOffset) &&
                    offset.Offset == Math.Clamp(
                        checked(alignedOffset - 8),
                        MinimumOffset,
                        0)))
            {
                return null;
            }

            return new DeviceTuningCurveSet(
                zeroOffset,
                aligned,
                alignedMinus8);
        }
        catch (Exception exception) when (exception is
            JsonException or InvalidOperationException or OverflowException)
        {
            // Completed session JSON is retained historical input and remains
            // untrusted even though it was originally produced by this service.
            return null;
        }
    }

    private static bool ValidStatistics(MeasurementResult measurement)
    {
        var statistics = measurement.Statistics;
        return statistics.MinimumMicrovolts is
                >= MinimumVoltageMicrovolts and
                <= MaximumVoltageMicrovolts &&
            statistics.MaximumMicrovolts is
                >= MinimumVoltageMicrovolts and
                <= MaximumVoltageMicrovolts &&
            statistics.MinimumMicrovolts <= statistics.MaximumMicrovolts &&
            double.IsFinite(statistics.MeanMicrovolts) &&
            statistics.MeanMicrovolts is
                >= MinimumVoltageMicrovolts and
                <= MaximumVoltageMicrovolts &&
            double.IsFinite(statistics.MedianMicrovolts) &&
            statistics.MedianMicrovolts is
                >= MinimumVoltageMicrovolts and
                <= MaximumVoltageMicrovolts &&
            double.IsFinite(statistics.TrimmedMeanMicrovolts) &&
            statistics.TrimmedMeanMicrovolts is
                >= MinimumVoltageMicrovolts and
                <= MaximumVoltageMicrovolts &&
            Math.Abs(
                statistics.TrimmedMeanMicrovolts -
                measurement.RepresentativeMicrovolts) <= 1.0 &&
            double.IsFinite(statistics.StandardDeviationMicrovolts) &&
            statistics.StandardDeviationMicrovolts >= 0 &&
            double.IsFinite(statistics.AverageIntervalMilliseconds) &&
            statistics.AverageIntervalMilliseconds >= 0 &&
            double.IsFinite(statistics.MaximumIntervalMilliseconds) &&
            statistics.MaximumIntervalMilliseconds >=
                statistics.AverageIntervalMilliseconds;
    }
```
