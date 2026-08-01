using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public static class Sampling
{
    public static VoltageStatistics Calculate(
        IReadOnlyList<VoltageSample> samples,
        int minimumValidSamples = 2,
        double maximumStandardDeviationV = double.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumValidSamples, 2);
        if (samples.Count < minimumValidSamples)
            throw new SensorException(
                $"Received {samples.Count} samples; need at least {minimumValidSamples}.");
        if (samples.Any(sample => !double.IsFinite(sample.VoltageV) || sample.VoltageV <= 0))
            throw new SensorException("Voltage samples must be finite and positive.");
        if (samples.Zip(samples.Skip(1)).Any(pair =>
                pair.Second.MonotonicNanoseconds <= pair.First.MonotonicNanoseconds))
            throw new SensorException("Sample monotonic timestamps must be strictly increasing.");

        var ordered = samples.Select(sample => sample.VoltageV).Order().ToArray();
        // A symmetric 25% trim rejects both low and high transients without
        // biasing the representative voltage. For counts that are not a
        // multiple of four, floor the per-side trim so both tails always lose
        // the same number of samples. This also guarantees at least one value
        // remains (and at least two for the supported minimum sample count).
        var trimCount = Math.Min(ordered.Length / 4, (ordered.Length - 1) / 2);
        var trimmed = ordered.Skip(trimCount).Take(ordered.Length - trimCount * 2).ToArray();
        var mean = ordered.Average();
        var variance = ordered.Sum(value => Math.Pow(value - mean, 2)) / ordered.Length;
        var intervals = samples.Zip(samples.Skip(1), (left, right) =>
            (right.MonotonicNanoseconds - left.MonotonicNanoseconds) / 1_000_000d).ToArray();
        var result = new VoltageStatistics(
            samples.Count,
            ordered[0],
            ordered[^1],
            mean,
            ordered.Length % 2 == 0
                ? (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2
                : ordered[ordered.Length / 2],
            trimmed.Average(),
            Math.Sqrt(variance),
            intervals.Average(),
            intervals.Max());
        if (result.StandardDeviationV > maximumStandardDeviationV)
            throw new MeasurementUnstableException(
                $"Sample standard deviation {result.StandardDeviationV:F6} V exceeds " +
                $"{maximumStandardDeviationV:F6} V.");
        return result;
    }
}
