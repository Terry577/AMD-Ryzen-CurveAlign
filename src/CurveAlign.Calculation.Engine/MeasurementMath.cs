// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

internal static class MeasurementMath
{
    public static VoltageWindowStatistics Calculate(
        IReadOnlyList<RawVoltageSample> samples,
        int minimumValidSamples,
        int maximumStandardDeviationMicrovolts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumValidSamples, 2);
        if (samples.Count < minimumValidSamples)
            throw new EngineEvidenceException("insufficient_samples");
        if (samples.Any(sample => sample.Microvolts <= 0))
            throw new EngineEvidenceException("invalid_voltage_sample");
        if (samples.Zip(samples.Skip(1)).Any(pair =>
                pair.Second.TimestampNanoseconds <= pair.First.TimestampNanoseconds))
        {
            throw new EngineEvidenceException("non_monotonic_sample_timestamp");
        }

        var ordered = samples
            .Select(sample => sample.Microvolts)
            .Order()
            .ToArray();
        var trimCount = Math.Min(ordered.Length / 4, (ordered.Length - 1) / 2);
        var trimmed = ordered
            .Skip(trimCount)
            .Take(ordered.Length - trimCount * 2)
            .ToArray();
        var mean = ordered.Average(value => (double)value);
        var variance = ordered.Sum(value => Math.Pow(value - mean, 2)) / ordered.Length;
        var intervals = samples.Zip(samples.Skip(1), (left, right) =>
                (right.TimestampNanoseconds - left.TimestampNanoseconds) / 1_000_000d)
            .ToArray();
        var result = new VoltageWindowStatistics(
            samples.Count,
            ordered[0],
            ordered[^1],
            mean,
            ordered.Length % 2 == 0
                ? (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2d
                : ordered[ordered.Length / 2],
            trimmed.Average(value => (double)value),
            Math.Sqrt(variance),
            intervals.Average(),
            intervals.Max());
        if (result.StandardDeviationMicrovolts > maximumStandardDeviationMicrovolts)
            throw new EngineEvidenceException("unstable_voltage_window");
        return result;
    }

    public static bool IsVoltageMatch(double measured, double reference, double tolerance) =>
        Math.Abs(Math.Abs(measured - reference)) <= tolerance;

    public static bool CrossedReference(double previous, double current, double reference) =>
        (previous - reference) * (current - reference) < 0;

    public static MeasurementState SelectNearest(
        MeasurementState first,
        MeasurementState second)
    {
        var firstError = Math.Abs(first.RepresentativeMicrovolts - first.ReferenceMicrovolts);
        var secondError = Math.Abs(second.RepresentativeMicrovolts - second.ReferenceMicrovolts);
        if (firstError < secondError)
            return first;
        if (secondError < firstError)
            return second;
        return first.Offset >= second.Offset ? first : second;
    }

    public static long NextLowerTarget(double defaultMicrovolts)
    {
        var millivolts = (long)Math.Floor(defaultMicrovolts / 1000d + 1e-9);
        var target = millivolts / 50 * 50;
        if (target >= millivolts)
            target -= 50;
        return checked(target * 1000);
    }

    public static long FollowingTarget(long currentTargetMicrovolts) =>
        checked(currentTargetMicrovolts - 20_000);
}

internal sealed class EngineEvidenceException(string reasonCode) : Exception(reasonCode)
{
    public string ReasonCode { get; } = reasonCode;
}
