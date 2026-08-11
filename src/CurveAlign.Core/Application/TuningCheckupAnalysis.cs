using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public static class TuningCheckupAnalysis
{
    public const int BaselineObservationSeconds = 30;
    public const int BoostWarmupSeconds = 2;
    public const int BoostMeasurementSeconds = 3;
    public const int HeavyWarmupSeconds = 10;
    public const int MinimumSteadySeconds = 180;
    public const int MaximumSteadySeconds = 600;
    public const int StabilityWindowSeconds = 120;
    public const int StabilityCheckIntervalSeconds = 10;
    public const int RequiredConsecutiveStableChecks = 3;

    public static PhysicalCoreTelemetry AggregatePhysicalCores(
        SystemTelemetrySample sample,
        IReadOnlyDictionary<int, IReadOnlyList<ProcessorCoordinate>> topology)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(topology);
        if (topology.Count == 0 || topology.Keys.Any(core => core < 0))
            throw new InvalidDataException("The physical-core topology is invalid.");

        var expectedTargets = topology.Values
            .SelectMany(value => value)
            .ToArray();
        if (expectedTargets.Length == 0 ||
            expectedTargets.Distinct().Count() != expectedTargets.Length)
        {
            throw new InvalidDataException("The sibling topology is incomplete or duplicated.");
        }
        var observed = sample.Targets.ToDictionary(
            target => new ProcessorCoordinate(target.Group, target.Processor));
        if (observed.Count != sample.Targets.Count ||
            observed.Count != expectedTargets.Length ||
            expectedTargets.Any(target => !observed.ContainsKey(target)))
        {
            throw new InvalidDataException(
                "System telemetry does not exactly match the live logical topology.");
        }

        var byCore = new SortedDictionary<int, double>();
        foreach (var pair in topology.OrderBy(pair => pair.Key))
        {
            if (pair.Value.Count == 0)
                throw new InvalidDataException("A physical core has no logical sibling target.");
            var effective = pair.Value.Max(target => observed[target].EffectiveMhz);
            if (!double.IsFinite(effective) || effective is < 0 or > 10_000)
                throw new InvalidDataException("A physical-core effective clock is invalid.");
            byCore.Add(pair.Key, effective);
        }
        var values = byCore.Values.ToArray();
        return new PhysicalCoreTelemetry(
            byCore,
            values.Average(),
            values.Min(),
            values.Max());
    }

    public static TuningCheckupObservation CreateObservation(
        TuningCheckupPhase phase,
        SystemTelemetrySample sample,
        PhysicalCoreTelemetry physical,
        bool allWorkersHealthy)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(physical);
        return new TuningCheckupObservation(
            phase,
            sample.WallTimeUtc,
            checked((int)Math.Min(int.MaxValue, sample.ElapsedMilliseconds)),
            Round(sample.CpuTemperatureCelsius * 1_000d),
            Round(sample.VcoreVolts * 1_000_000d),
            Round(sample.PackagePowerWatts * 1_000d),
            Round(physical.AverageEffectiveFrequencyMhz),
            Round(physical.MinimumEffectiveFrequencyMhz),
            Round(physical.MaximumEffectiveFrequencyMhz),
            allWorkersHealthy);
    }

    public static TuningCheckupStabilityResult EvaluateStability(
        IReadOnlyList<TuningCheckupObservation> observations,
        DateTimeOffset evaluationTimeUtc,
        TimeSpan expectedInterval)
    {
        ArgumentNullException.ThrowIfNull(observations);
        _ = evaluationTimeUtc;
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            expectedInterval,
            TimeSpan.Zero);
        var evaluationElapsed = observations
            .Where(sample => sample.Phase == TuningCheckupPhase.SteadyLoad)
            .Select(sample => sample.ElapsedMilliseconds)
            .DefaultIfEmpty()
            .Max();
        var windowStart = evaluationElapsed - StabilityWindowSeconds * 1_000;
        var window = observations
            .Where(sample =>
                sample.Phase == TuningCheckupPhase.SteadyLoad &&
                sample.ElapsedMilliseconds >= windowStart &&
                sample.ElapsedMilliseconds <= evaluationElapsed)
            .OrderBy(sample => sample.ElapsedMilliseconds)
            .ToArray();
        var expectedSamples = StabilityWindowSeconds / expectedInterval.TotalSeconds;
        var coverage = expectedSamples <= 0 ? 0 : Math.Min(1, window.Length / expectedSamples);
        if (window.Length < 4)
        {
            return new TuningCheckupStabilityResult(
                false,
                coverage,
                double.PositiveInfinity,
                double.PositiveInfinity,
                double.PositiveInfinity,
                double.PositiveInfinity,
                double.PositiveInfinity,
                double.PositiveInfinity,
                false);
        }

        var temperature = window.Select(value => value.TemperatureMilliCelsius / 1_000d).ToArray();
        var power = window.Select(value => value.PackagePowerMilliwatts / 1_000d).ToArray();
        var frequency = window.Select(value => (double)value.AverageEffectiveFrequencyMhz).ToArray();
        var slope = AbsoluteLinearSlopePerMinute(window, temperature);
        var temperatureRange = temperature.Max() - temperature.Min();
        var half = window.Length / 2;
        var firstIndexes = Enumerable.Range(0, half).ToArray();
        var secondIndexes = Enumerable.Range(half, window.Length - half).ToArray();
        var powerHalfDifference = HalfDifference(power, firstIndexes, secondIndexes);
        var frequencyHalfDifference = HalfDifference(frequency, firstIndexes, secondIndexes);
        var powerCv = CoefficientOfVariation(power);
        var frequencyCv = CoefficientOfVariation(frequency);
        var workersHealthy = window.All(sample => sample.AllWorkersHealthy);
        var satisfied =
            coverage >= 0.95 &&
            slope <= 0.25 &&
            temperatureRange <= 3.0 &&
            powerHalfDifference <= 3.0 &&
            powerCv <= 5.0 &&
            frequencyHalfDifference <= 2.0 &&
            frequencyCv <= 3.0 &&
            workersHealthy;
        return new TuningCheckupStabilityResult(
            satisfied,
            coverage,
            slope,
            temperatureRange,
            powerHalfDifference,
            powerCv,
            frequencyHalfDifference,
            frequencyCv,
            workersHealthy);
    }

    public static TuningCheckupStageSummary SummarizeStage(
        string phase,
        int plannedDurationSeconds,
        int phaseStartElapsedMilliseconds,
        IReadOnlyList<TuningCheckupObservation> observations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(observations);
        if (plannedDurationSeconds <= 0 || plannedDurationSeconds % 5 != 0 ||
            phaseStartElapsedMilliseconds < 0)
        {
            throw new InvalidDataException("The planned checkup-stage boundary is invalid.");
        }
        var phaseEnd = checked(phaseStartElapsedMilliseconds + plannedDurationSeconds * 1_000);
        var ordered = observations
            .Where(sample =>
                sample.ElapsedMilliseconds >= phaseStartElapsedMilliseconds &&
                sample.ElapsedMilliseconds < phaseEnd)
            .OrderBy(sample => sample.ElapsedMilliseconds)
            .ToArray();
        if (ordered.Length == 0)
            throw new InvalidDataException("A checkup stage cannot be summarized without samples.");
        var trend = DownsampleFiveSeconds(
            phase,
            phaseStartElapsedMilliseconds,
            plannedDurationSeconds,
            ordered);
        return new TuningCheckupStageSummary(
            phase,
            plannedDurationSeconds,
            ordered.Length,
            Round(trend.Average(value => value.TemperatureMilliCelsius)),
            ordered.Max(value => value.TemperatureMilliCelsius),
            Round(trend.Average(value => value.VcoreMicrovolts)),
            Round(trend.Average(value => value.PackagePowerMilliwatts)),
            ordered.Max(value => value.PackagePowerMilliwatts),
            Round(trend.Average(value => value.AverageEffectiveFrequencyMhz)),
            ordered.Min(value => value.MinimumEffectiveFrequencyMhz),
            ordered.Max(value => value.MaximumEffectiveFrequencyMhz));
    }

    public static IReadOnlyList<TuningCheckupTrendPoint> DownsampleFiveSeconds(
        string phase,
        int phaseStartElapsedMilliseconds,
        int plannedDurationSeconds,
        IReadOnlyList<TuningCheckupObservation> observations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(observations);
        if (phaseStartElapsedMilliseconds < 0 ||
            plannedDurationSeconds <= 0 || plannedDurationSeconds % 5 != 0)
        {
            throw new InvalidDataException("The planned trend boundary is invalid.");
        }
        var result = new List<TuningCheckupTrendPoint>(plannedDurationSeconds / 5);
        for (var sequence = 0; sequence < plannedDurationSeconds / 5; sequence++)
        {
            var from = checked(phaseStartElapsedMilliseconds + sequence * 5_000);
            var to = checked(from + 5_000);
            var values = observations.Where(value =>
                    value.ElapsedMilliseconds >= from && value.ElapsedMilliseconds < to)
                .ToArray();
            if (values.Length == 0)
                throw new InvalidDataException("A planned 5-second trend bucket is empty.");
            if (values.Length > 11)
                throw new InvalidDataException("A planned 5-second trend bucket is overfilled.");
            result.Add(new TuningCheckupTrendPoint(
                phase,
                sequence,
                (sequence + 1) * 5,
                values.Length,
                Round(values.Average(value => value.TemperatureMilliCelsius)),
                Round(values.Average(value => value.VcoreMicrovolts)),
                Round(values.Average(value => value.PackagePowerMilliwatts)),
                Round(values.Average(value => value.AverageEffectiveFrequencyMhz))));
        }
        return result;
    }

    public static TuningCheckupEvidence EvaluateEvidence(
        int? maximumTemperatureCelsius,
        TuningCheckupStageSummary steady,
        IReadOnlyList<TuningCheckupCoreBoost> boost,
        int fmaxMhz,
        double heavyFirstAverageMhz,
        double heavyLastAverageMhz,
        IReadOnlyDictionary<int, int> offsets,
        IReadOnlyDictionary<int, int>? aligned,
        IReadOnlyDictionary<int, int>? alignedMinus8)
    {
        ArgumentNullException.ThrowIfNull(steady);
        ArgumentNullException.ThrowIfNull(boost);
        ArgumentNullException.ThrowIfNull(offsets);
        double? averageHeadroom = maximumTemperatureCelsius is { } limit
            ? limit - steady.AverageTemperatureMilliCelsius / 1_000d
            : null;
        double? peakHeadroom = maximumTemperatureCelsius is { } peakLimit
            ? peakLimit - steady.PeakTemperatureMilliCelsius / 1_000d
            : null;
        var thermal = averageHeadroom switch
        {
            null => TuningCheckupThermalEvidence.InsufficientReference,
            > 10 => TuningCheckupThermalEvidence.HeadroomAvailable,
            >= 5 => TuningCheckupThermalEvidence.LimitedHeadroom,
            _ => TuningCheckupThermalEvidence.NearLimit,
        };
        var frequencyChange = PercentChange(heavyFirstAverageMhz, heavyLastAverageMhz);
        var frequency = frequencyChange switch
        {
            < -3 => TuningCheckupFrequencyEvidence.Declined,
            >= -2 and <= 2 => TuningCheckupFrequencyEvidence.Maintained,
            _ => TuningCheckupFrequencyEvidence.Variable,
        };
        var highestBoost = boost.Count == 0
            ? 0
            : boost.Max(value => value.PeakEffectiveFrequencyMhz);
        var co = EvaluateCoAggressiveness(offsets, aligned, alignedMinus8);
        var coolingSuggestion =
            (thermal == TuningCheckupThermalEvidence.NearLimit || peakHeadroom is <= 2) &&
            frequency == TuningCheckupFrequencyEvidence.Declined;
        return new TuningCheckupEvidence(
            thermal,
            peakHeadroom is <= 2,
            averageHeadroom,
            peakHeadroom,
            frequency,
            highestBoost - fmaxMhz,
            frequencyChange,
            co,
            coolingSuggestion);
    }

    public static TuningCheckupCoAggressiveness EvaluateCoAggressiveness(
        IReadOnlyDictionary<int, int> offsets,
        IReadOnlyDictionary<int, int>? aligned,
        IReadOnlyDictionary<int, int>? alignedMinus8)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        if (offsets.Count != 0 && offsets.Values.All(value => value == 0))
            return TuningCheckupCoAggressiveness.Default;
        if (offsets.Count == 0 || aligned is null || alignedMinus8 is null ||
            !SameKeys(offsets, aligned) || !SameKeys(offsets, alignedMinus8))
        {
            return TuningCheckupCoAggressiveness.NoReference;
        }
        if (SameValues(offsets, aligned))
            return TuningCheckupCoAggressiveness.Aligned;
        if (SameValues(offsets, alignedMinus8))
            return TuningCheckupCoAggressiveness.AlignedToMinus8;
        if (offsets.All(pair => pair.Value >= aligned[pair.Key]) &&
            offsets.Any(pair => pair.Value > aligned[pair.Key]))
        {
            return TuningCheckupCoAggressiveness.MoreConservative;
        }
        if (offsets.All(pair =>
                pair.Value <= aligned[pair.Key] &&
                pair.Value >= alignedMinus8[pair.Key]))
        {
            return TuningCheckupCoAggressiveness.AlignedToMinus8;
        }
        if (offsets.All(pair => pair.Value <= alignedMinus8[pair.Key]) &&
            offsets.Any(pair => pair.Value < alignedMinus8[pair.Key]))
        {
            return TuningCheckupCoAggressiveness.MoreAggressive;
        }
        return TuningCheckupCoAggressiveness.CustomMixed;
    }

    private static bool SameKeys(
        IReadOnlyDictionary<int, int> first,
        IReadOnlyDictionary<int, int> second) =>
        first.Count == second.Count && first.Keys.All(second.ContainsKey);

    private static bool SameValues(
        IReadOnlyDictionary<int, int> first,
        IReadOnlyDictionary<int, int> second) =>
        first.All(pair => second[pair.Key] == pair.Value);

    private static double AbsoluteLinearSlopePerMinute(
        IReadOnlyList<TuningCheckupObservation> samples,
        IReadOnlyList<double> values)
    {
        var origin = samples[0].ElapsedMilliseconds;
        var x = samples.Select(value =>
            (value.ElapsedMilliseconds - origin) / 60_000d).ToArray();
        var xMean = x.Average();
        var yMean = values.Average();
        var denominator = x.Sum(value => Math.Pow(value - xMean, 2));
        if (denominator <= 0)
            return double.PositiveInfinity;
        var numerator = x.Select((value, index) =>
            (value - xMean) * (values[index] - yMean)).Sum();
        return Math.Abs(numerator / denominator);
    }

    private static double HalfDifference(
        IReadOnlyList<double> values,
        IReadOnlyList<int> first,
        IReadOnlyList<int> second)
    {
        if (first.Count == 0 || second.Count == 0)
            return double.PositiveInfinity;
        var initial = first.Average(index => values[index]);
        var final = second.Average(index => values[index]);
        var denominator = Math.Max(Math.Abs(initial), Math.Abs(final));
        return !double.IsFinite(initial) || !double.IsFinite(final) ||
               denominator < double.Epsilon
            ? double.PositiveInfinity
            : Math.Abs(final - initial) / denominator * 100d;
    }

    private static double CoefficientOfVariation(IReadOnlyList<double> values)
    {
        var mean = values.Average();
        if (!double.IsFinite(mean) || Math.Abs(mean) < double.Epsilon)
            return double.PositiveInfinity;
        var variance = values.Sum(value => Math.Pow(value - mean, 2)) / values.Count;
        return Math.Sqrt(variance) / Math.Abs(mean) * 100d;
    }

    private static double PercentChange(double initial, double final) =>
        !double.IsFinite(initial) || !double.IsFinite(final) || Math.Abs(initial) < double.Epsilon
            ? double.PositiveInfinity
            : (final - initial) / Math.Abs(initial) * 100d;

    private static int Round(double value)
    {
        if (!double.IsFinite(value) || value is < int.MinValue or > int.MaxValue)
            throw new InvalidDataException("A tuning-checkup aggregate is out of range.");
        return checked((int)Math.Round(value, MidpointRounding.AwayFromZero));
    }
}
