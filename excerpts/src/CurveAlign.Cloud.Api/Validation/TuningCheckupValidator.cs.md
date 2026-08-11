# `src/CurveAlign.Cloud.Api/Validation/TuningCheckupValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static TuningCheckupEvaluation Evaluate(
        TuningCheckupReportRequest request,
        TuningCheckupTemperatureReference? reference)
    {
        var profileHashMatches = FixedHashEquals(
            request.ProfilePayloadSha256,
            TuningCheckupProtocol.ComputeProfilePayloadSha256(
                request.StandardFmaxMhz,
                request.MaximumOperatingTemperatureCelsius,
                request.TemperatureReferenceRevision));
        var referenceMatches = profileHashMatches &&
            request.MaximumOperatingTemperatureCelsius is { } submittedMax &&
            reference is not null &&
            submittedMax == reference.MaximumOperatingTemperatureCelsius &&
            string.Equals(
                request.TemperatureReferenceRevision,
                reference.SourceRevision,
                StringComparison.Ordinal);

        var summaryMatches = SummariesMatchTrends(request);
        var evidenceWorkersHealthy =
            request.MinimumActiveWorkers == request.WorkerCount &&
            HasMinimumHeartbeatCoverage(request);
        var telemetryCoverageValid = HasCompleteTelemetryCoverage(request);
        var workerClaimConsistent =
            request.AllWorkloadWorkersHealthy == evidenceWorkersHealthy;
        var serverWorkerCoverageValid =
            evidenceWorkersHealthy && telemetryCoverageValid;
        var trendSteady =
            evidenceWorkersHealthy && ComputeSteadyState(request);
        var steadyClaimConsistent =
            !request.SteadyStateReached || trendSteady;
        var computedSteady =
            request.SteadyStateReached && trendSteady;
        var expectedWorkload = string.Equals(
                request.WorkloadProfile,
                TuningCheckupProtocol.WorkloadSuiteProfile,
                StringComparison.Ordinal) &&
            request.WorkloadRevision ==
                TuningCheckupProtocol.WorkloadSuiteRevision &&
            string.Equals(
                request.TelemetrySchemaVersion,
                "2",
                StringComparison.Ordinal) &&
            IsCompatibleArcaVersion(request.ArcaVersion);
        var serverProtocolValid = request.ProtocolValid &&
            request.Completed &&
            expectedWorkload &&
            summaryMatches &&
            workerClaimConsistent &&
            steadyClaimConsistent;

        var reasons = new List<string>();
        if (!request.Completed)
            reasons.Add("incomplete");
        if (!request.ProtocolValid)
            reasons.Add("protocol_invalid");
        if (!serverProtocolValid && request.ProtocolValid)
            reasons.Add("server_protocol_mismatch");
        if (!request.ConfigurationUnchanged)
            reasons.Add("configuration_changed");
        if (!request.AllWorkloadWorkersHealthy || !evidenceWorkersHealthy)
            reasons.Add("workload_workers_unhealthy");
        if (!telemetryCoverageValid)
            reasons.Add("telemetry_coverage_incomplete");
        if (!request.SteadyStateReached || !computedSteady)
            reasons.Add("steady_state_not_reached");
        if (!referenceMatches)
            reasons.Add("temperature_reference_missing_or_unverified");

        return new TuningCheckupEvaluation(
            serverProtocolValid,
            serverWorkerCoverageValid,
            computedSteady,
            referenceMatches,
            reasons.Count == 0,
            reasons);
    }

    private static void ValidateOffsets(
        TuningCheckupReportRequest request,
        IDictionary<string, string[]> errors)
    {
        if (request.Offsets is null ||
            request.Offsets.Count != request.PhysicalCoreCount ||
            request.Offsets.Any(static offset => offset is null) ||
            request.Offsets.Where((offset, index) =>
                    offset.CoreIndex != index || offset.Offset is < -50 or > 50)
                .Any())
        {
            errors["offsets"] =
                ["Must contain one ordered -50..50 offset for every physical core."];
        }
    }

    private static void ValidateStagesAndTrends(
        TuningCheckupReportRequest request,
        IDictionary<string, string[]> errors)
    {
        if (request.Stages is null ||
            request.Stages.Count != ExpectedPhases.Length ||
            request.Stages.Any(static stage => stage is null) ||
            request.Stages.Where((stage, index) =>
                    !string.Equals(
                        stage.Phase,
                        ExpectedPhases[index],
                        StringComparison.Ordinal))
                .Any())
        {
            errors["stages"] =
                ["Must contain the four exact ordered tuning-checkup phases."];
            return;
        }

        var invalidStage = false;
        foreach (var stage in request.Stages)
        {
            var maximumDuration = stage.Phase switch
            {
                "baseline_observation" => BaselineDurationSeconds,
                "boost_probe" => request.PhysicalCoreCount *
                    TrendIntervalSeconds * 2,
                "heavy_warmup" => HeavyWarmupDurationSeconds,
                "steady_load" => MaximumSteadyDurationSeconds,
                _ => 0,
            };
            if (stage.DurationSeconds < 0 ||
                stage.DurationSeconds > maximumDuration ||
                stage.DurationSeconds % TrendIntervalSeconds != 0 ||
                stage.SampleCount < 0 ||
                stage.SampleCount >
                    stage.DurationSeconds / TrendIntervalSeconds *
                    MaximumSamplesPerTrendBucket ||
                !ValidStageMetrics(stage))
            {
                invalidStage = true;
            }
        }
        if (request.Stages[0].DurationSeconds != BaselineDurationSeconds ||
            request.Stages[1].DurationSeconds <
                request.PhysicalCoreCount * TrendIntervalSeconds ||
            request.Stages[2].DurationSeconds !=
                HeavyWarmupDurationSeconds ||
            request.Stages[3].DurationSeconds is < MinimumSteadyDurationSeconds
                or > MaximumSteadyDurationSeconds ||
            (request.SteadyStateReached &&
                (request.Stages[3].DurationSeconds < 200 ||
                 request.Stages[3].DurationSeconds % 10 != 0)) ||
            (!request.SteadyStateReached &&
                request.Stages[3].DurationSeconds !=
                    MaximumSteadyDurationSeconds))
        {
            invalidStage = true;
        }
        if (invalidStage)
        {
            errors["stages"] =
                ["Stage durations, samples, or integer summaries are invalid."];
        }

        var expectedSamples = request.Stages.Sum(
            static stage => stage.DurationSeconds * 2);
        var validSamples = request.Stages.Sum(static stage => stage.SampleCount);
        if (request.ExpectedTelemetrySampleCount != expectedSamples ||
            request.ValidTelemetrySampleCount != validSamples)
        {
            errors["telemetrySampleCount"] =
                ["Telemetry totals must equal the signed stage evidence."];
        }
        var expectedWorkloadHeartbeats =
            (request.Stages[2].DurationSeconds +
             request.Stages[3].DurationSeconds) * 2;
        var maximumWorkloadHeartbeats =
            expectedWorkloadHeartbeats /
            ExpectedSamplesPerTrendBucket *
            MaximumSamplesPerTrendBucket;
        if (request.WorkloadHeartbeatCount > maximumWorkloadHeartbeats)
        {
            errors["workloadHeartbeatCount"] =
                ["Exceeds the bounded warmup and steady-load heartbeat windows."];
        }

        if (request.Trend5Seconds is null)
        {
            errors["trend5Seconds"] = ["The 5-second trend is required."];
            return;
        }
        var trendIndex = 0;
        foreach (var stage in request.Stages)
        {
            var expectedPoints = stage.DurationSeconds / TrendIntervalSeconds;
            for (var sequence = 0; sequence < expectedPoints; sequence++)
            {
                if (trendIndex >= request.Trend5Seconds.Count)
                {
                    errors["trend5Seconds"] =
                        ["The 5-second trend does not completely cover every phase."];
                    return;
                }
                var point = request.Trend5Seconds[trendIndex++];
                if (point is null ||
                    !string.Equals(
                        point.Phase,
                        stage.Phase,
                        StringComparison.Ordinal) ||
                    point.Sequence != sequence ||
                    point.ElapsedSeconds !=
                        (sequence + 1) * TrendIntervalSeconds ||
                    !ValidTrendPoint(point))
                {
                    errors["trend5Seconds"] =
                        ["The 5-second trend must be ordered, continuous, and bounded."];
                    return;
                }
            }
        }
        if (trendIndex != request.Trend5Seconds.Count)
        {
            errors["trend5Seconds"] =
                ["The 5-second trend contains unexpected points."];
            return;
        }
        foreach (var stage in request.Stages)
        {
            var bucketSamples = request.Trend5Seconds
                .Where(point => string.Equals(
                    point.Phase,
                    stage.Phase,
                    StringComparison.Ordinal))
                .Sum(static point => point.SampleCount);
            if (bucketSamples != stage.SampleCount)
            {
                errors["trend5Seconds"] =
                    ["Each stage sample count must equal its 5-second buckets."];
                return;
            }
        }
    }

    private static void ValidateCoreBoost(
        TuningCheckupReportRequest request,
        IDictionary<string, string[]> errors)
    {
        if (request.CoreBoost is null ||
            request.CoreBoost.Count != request.PhysicalCoreCount ||
            request.CoreBoost.Any(static boost => boost is null) ||
            request.CoreBoost.Where((boost, index) =>
                    boost.CoreIndex != index ||
                    boost.AverageEffectiveFrequencyMhz is < 1 or > 10_000 ||
                    boost.PeakEffectiveFrequencyMhz is < 1 or > 10_000 ||
                    boost.PeakEffectiveFrequencyMhz <
                        boost.AverageEffectiveFrequencyMhz ||
                    boost.AverageVcoreMicrovolts is <= 0 or > 2_000_000)
                .Any())
        {
            errors["coreBoost"] =
                ["Must contain one ordered and bounded boost result per physical core."];
        }
    }

    private static bool ValidStageMetrics(TuningCheckupStage stage)
    {
        if (stage.SampleCount == 0)
        {
            return stage.AverageTemperatureMilliCelsius == 0 &&
                stage.PeakTemperatureMilliCelsius == 0 &&
                stage.AverageVcoreMicrovolts == 0 &&
                stage.AveragePackagePowerMilliwatts == 0 &&
                stage.PeakPackagePowerMilliwatts == 0 &&
                stage.AverageEffectiveFrequencyMhz == 0 &&
                stage.MinimumEffectiveFrequencyMhz == 0 &&
                stage.MaximumEffectiveFrequencyMhz == 0;
        }
        return stage.AverageTemperatureMilliCelsius is >= -50_000 and <= 150_000 &&
            stage.PeakTemperatureMilliCelsius is >= -50_000 and <= 150_000 &&
            stage.PeakTemperatureMilliCelsius >=
                stage.AverageTemperatureMilliCelsius &&
            stage.AverageVcoreMicrovolts is > 0 and <= 2_000_000 &&
            stage.AveragePackagePowerMilliwatts is >= 0 and <= 2_000_000 &&
            stage.PeakPackagePowerMilliwatts is >= 0 and <= 2_000_000 &&
            stage.PeakPackagePowerMilliwatts >=
                stage.AveragePackagePowerMilliwatts &&
            stage.MinimumEffectiveFrequencyMhz is >= 0 and <= 10_000 &&
            stage.AverageEffectiveFrequencyMhz is >= 0 and <= 10_000 &&
            stage.MaximumEffectiveFrequencyMhz is >= 0 and <= 10_000 &&
            stage.MinimumEffectiveFrequencyMhz <=
                stage.AverageEffectiveFrequencyMhz &&
            stage.AverageEffectiveFrequencyMhz <=
                stage.MaximumEffectiveFrequencyMhz;
    }

    private static bool ValidTrendPoint(TuningCheckupTrendPoint point)
    {
        if (point.SampleCount is < 1 or > MaximumSamplesPerTrendBucket)
            return false;
        return point.TemperatureMilliCelsius is >= -50_000 and <= 150_000 &&
            point.VcoreMicrovolts is > 0 and <= 2_000_000 &&
            point.PackagePowerMilliwatts is >= 0 and <= 2_000_000 &&
            point.AverageEffectiveFrequencyMhz is >= 0 and <= 10_000;
    }

    private static bool SummariesMatchTrends(
        TuningCheckupReportRequest request)
    {
        foreach (var stage in request.Stages)
        {
            var points = request.Trend5Seconds
                .Where(point => string.Equals(
                    point.Phase,
                    stage.Phase,
                    StringComparison.Ordinal))
                .ToArray();
            if (points.Length == 0)
            {
                if (stage.SampleCount != 0)
                    return false;
                continue;
            }
            if (!Near(
                    stage.AverageTemperatureMilliCelsius,
                    points.Average(static point =>
                        point.TemperatureMilliCelsius),
                    2) ||
                !Near(
                    stage.AverageVcoreMicrovolts,
                    points.Average(static point => point.VcoreMicrovolts),
                    2) ||
                !Near(
                    stage.AveragePackagePowerMilliwatts,
                    points.Average(static point =>
                        point.PackagePowerMilliwatts),
                    2) ||
                !Near(
                    stage.AverageEffectiveFrequencyMhz,
                    points.Average(static point =>
                        point.AverageEffectiveFrequencyMhz),
                    2) ||
                stage.PeakTemperatureMilliCelsius < points.Max(
                    static point => point.TemperatureMilliCelsius) ||
                stage.PeakPackagePowerMilliwatts < points.Max(
                    static point => point.PackagePowerMilliwatts) ||
                stage.MinimumEffectiveFrequencyMhz > points.Min(
                    static point => point.AverageEffectiveFrequencyMhz) ||
                stage.MaximumEffectiveFrequencyMhz < points.Max(
                    static point => point.AverageEffectiveFrequencyMhz))
            {
                return false;
            }
        }
        return true;
    }

    private static bool HasMinimumHeartbeatCoverage(
        TuningCheckupReportRequest request)
    {
        var warmup = request.Stages.Single(
            static stage => stage.Phase == "heavy_warmup").DurationSeconds;
        var steady = request.Stages.Single(
            static stage => stage.Phase == "steady_load").DurationSeconds;
        var expected = (warmup + steady) * 2;
        return request.WorkloadHeartbeatCount >= MinimumCoverage(expected);
    }

    private static bool ComputeSteadyState(
        TuningCheckupReportRequest request)
    {
        var steady = request.Trend5Seconds
            .Where(static point => point.Phase == "steady_load")
            .ToArray();
        if (steady.Length < MinimumSteadyDurationSeconds /
            TrendIntervalSeconds)
        {
            return false;
        }
        if (steady.Length < 40)
            return false;
        for (var skippedTailPoints = 0;
             skippedTailPoints <= 4;
             skippedTailPoints += 2)
        {
            var window = steady
                .Take(steady.Length - skippedTailPoints)
                .TakeLast(24)
                .ToArray();
            if (!StableWindow(window))
                return false;
        }
        return true;
    }

    private static bool StableWindow(
        IReadOnlyList<TuningCheckupTrendPoint> window)
    {
        if (window.Sum(static point => point.SampleCount) <
            MinimumCoverage(
                window.Count * ExpectedSamplesPerTrendBucket))
        {
            return false;
        }
        var validWindow = window.ToArray();
        var temperatures = validWindow.Select(
            static point => (double)point.TemperatureMilliCelsius).ToArray();
        if (temperatures.Max() - temperatures.Min() > 3_000)
            return false;
        var temperatureSlopeMilliCelsiusPerMinute =
            LinearSlopePerMinute(
                validWindow,
                static point => point.TemperatureMilliCelsius);
        if (Math.Abs(temperatureSlopeMilliCelsiusPerMinute) > 250)
            return false;

        var powers = validWindow.Select(
            static point => (double)point.PackagePowerMilliwatts).ToArray();
        var frequencies = validWindow.Select(
            static point =>
                (double)point.AverageEffectiveFrequencyMhz).ToArray();
        if (CoefficientOfVariation(powers) > 0.05 ||
            CoefficientOfVariation(frequencies) > 0.03)
        {
            return false;
        }
        var half = window.Count / 2;
        var earlyWindow = window.Take(half).ToArray();
        var lateWindow = window.Skip(half).ToArray();
        var earlyPower = earlyWindow.Average(
            static point => (double)point.PackagePowerMilliwatts);
        var latePower = lateWindow.Average(
            static point => (double)point.PackagePowerMilliwatts);
        if (!WithinRelativeDrift(earlyPower, latePower, 0.03))
            return false;
        var earlyFrequency = earlyWindow.Average(
            static point => (double)point.AverageEffectiveFrequencyMhz);
        var lateFrequency = lateWindow.Average(
            static point => (double)point.AverageEffectiveFrequencyMhz);
        return WithinRelativeDrift(earlyFrequency, lateFrequency, 0.02);
    }

    private static double LinearSlopePerMinute(
        IReadOnlyList<TuningCheckupTrendPoint> points,
        Func<TuningCheckupTrendPoint, int> selector)
    {
        var averageX = points.Average(
            static point => (double)point.ElapsedSeconds);
        var averageY = points.Average(point => (double)selector(point));
        double numerator = 0;
        double denominator = 0;
        foreach (var point in points)
        {
            var x = point.ElapsedSeconds - averageX;
            numerator += x * (selector(point) - averageY);
            denominator += x * x;
        }
        return denominator == 0 ? double.PositiveInfinity :
            numerator / denominator * 60;
    }
```
