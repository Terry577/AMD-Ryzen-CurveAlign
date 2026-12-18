// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Calculation.Engine;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

// Recheck summaries against the captured 5-second series. A negative live determination is final.
public static class CheckupReview
{
    private const int TelemetryIntervalMilliseconds = 500;
    private const int TrendIntervalSeconds = 5;
    private const int ExpectedSamplesPerTrendBucket = 10;
    private const int MaximumSamplesPerTrendBucket = 11;
    private const int BaselineDurationSeconds = 30;
    private const int HeavyWarmupDurationSeconds = 10;
    private const int MinimumSteadyDurationSeconds = 180;
    private const int MaximumSteadyDurationSeconds = 600;
    private const double MinimumCoverageRatio = 0.95;
    private static readonly string[] ExpectedPhases =
    [
        "baseline_observation",
        "boost_probe",
        "heavy_warmup",
        "steady_load",
    ];

    public const string WorkloadSuite = "boost_probe_v1+render_stability_v1";

    public static string ProfileHash(int fmax, int? limit) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"{StandardFmaxLookup.TemperatureReference}|{fmax}|{limit}"))));

    public static TuningCheckupLocalReport Evaluate(TuningCheckupLocalReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var live = report.LiveSteadyStateReached ?? report.SteadyStateReached;
        ValidateStagesAndTrends(report with { SteadyStateReached = live }, errors);
        var protocol = errors.Count == 0 && report.Completed && report.ProtocolValid &&
            report.TelemetrySampleIntervalMilliseconds == TelemetryIntervalMilliseconds &&
            report.WorkloadProfile == WorkloadSuite && report.WorkloadRevision == 1 &&
            report.TelemetrySchemaVersion == ProductInfo.SystemTelemetrySchemaVersion &&
            IsCompatibleArcaVersion(report.ArcaVersion) && SummariesMatchTrends(report);
        var coverage = protocol && report.AllWorkloadWorkersHealthy &&
            report.MinimumActiveWorkers == report.WorkerCount &&
            HasMinimumHeartbeatCoverage(report) && HasCompleteTelemetryCoverage(report);
        var steady = coverage && report.ConfigurationUnchanged && live && report.SteadyStateReached &&
            ComputeSteadyState(report);
        var temperature = StandardFmaxLookup.Resolve(report.Identity.CpuModel).FmaxMhz == report.StandardFmaxMhz &&
            report.MaximumOperatingTemperatureCelsius is { } limit &&
            limit == StandardFmaxLookup.TemperatureLimit(report.Identity.CpuModel) &&
            report.TemperatureReferenceRevision == StandardFmaxLookup.TemperatureReference &&
            report.ProfilePayloadSha256 == ProfileHash(report.StandardFmaxMhz, limit);
        return report with
        {
            ProtocolValid = protocol,
            LiveSteadyStateReached = live,
            SteadyStateReached = steady,
            BaselineEligible = steady && temperature,
            ReviewResult = !protocol ? "inconsistent_evidence" : !coverage ? "incomplete_coverage"
                : !report.ConfigurationUnchanged ? "configuration_changed" : !steady ? "not_steady"
                : !temperature ? "no_temperature_reference" : "verified",
        };
    }

    private static void ValidateStagesAndTrends(
        TuningCheckupLocalReport request,
        Dictionary<string, string[]> errors)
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
                ["Telemetry totals must equal the stage evidence."];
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

    private static bool ValidStageMetrics(TuningCheckupStageSummary stage)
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
        TuningCheckupLocalReport request)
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
        TuningCheckupLocalReport request)
    {
        var warmup = request.Stages.Single(
            static stage => stage.Phase == "heavy_warmup").DurationSeconds;
        var steady = request.Stages.Single(
            static stage => stage.Phase == "steady_load").DurationSeconds;
        var expected = (warmup + steady) * 2;
        return request.WorkloadHeartbeatCount >= MinimumCoverage(expected);
    }

    private static bool HasCompleteTelemetryCoverage(
        TuningCheckupLocalReport request) =>
        request.ValidTelemetrySampleCount >=
            MinimumCoverage(request.ExpectedTelemetrySampleCount) &&
        request.Stages.All(stage => stage.SampleCount >=
            MinimumCoverage(stage.DurationSeconds * 2));

    private static int MinimumCoverage(int expected) =>
        (int)Math.Ceiling(expected * MinimumCoverageRatio);

    private static bool ComputeSteadyState(
        TuningCheckupLocalReport request)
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
        TuningCheckupTrendPoint[] window)
    {
        if (window.Sum(static point => point.SampleCount) <
            MinimumCoverage(
                window.Length * ExpectedSamplesPerTrendBucket))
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
        var half = window.Length / 2;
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

    private static bool WithinRelativeDrift(
        double first,
        double second,
        double relativeTolerance)
    {
        var reference = Math.Max(Math.Abs(first), Math.Abs(second));
        return reference > 0 &&
            Math.Abs(first - second) / reference <= relativeTolerance;
    }

    private static double CoefficientOfVariation(
        IReadOnlyList<double> values)
    {
        var average = values.Average();
        if (average <= 0)
            return double.PositiveInfinity;
        var variance = values.Average(value =>
            (value - average) * (value - average));
        return Math.Sqrt(variance) / average;
    }

    private static bool Near(int declared, double computed, int tolerance) =>
        Math.Abs(declared - computed) <= tolerance;

    private static bool IsCompatibleArcaVersion(string value) =>
        string.Equals(value, "0.5.0", StringComparison.Ordinal) ||
        IsArcaBuildMetadata(value);

    private static bool IsArcaBuildMetadata(string value)
    {
        const string prefix = "0.5.0+";
        if (!value.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var metadata = value[prefix.Length..];
        return metadata.Length > 0 &&
            metadata.Split('.').All(static identifier =>
                identifier.Length > 0 &&
                identifier.All(static character =>
                    char.IsAsciiLetterOrDigit(character) ||
                    character == '-'));
    }
}
