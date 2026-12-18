// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Diagnostics;

public static class SensorDiagnostics
{
    public static SensorDiagnosticSummary Analyze(
        IReadOnlyList<VoltageSample> samples,
        double targetIntervalMilliseconds)
    {
        if (!double.IsFinite(targetIntervalMilliseconds) ||
            targetIntervalMilliseconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetIntervalMilliseconds));

        var valid = samples.Where(sample =>
            double.IsFinite(sample.VoltageV) && sample.VoltageV > 0).ToArray();
        var intervals = valid.Zip(valid.Skip(1), (previous, current) =>
                (current.MonotonicNanoseconds - previous.MonotonicNanoseconds) / 1_000_000d)
            .Where(interval => interval > 0)
            .ToArray();
        var changes = valid.Zip(valid.Skip(1), (previous, current) => (previous, current))
            .Where(pair => pair.current.VoltageV != pair.previous.VoltageV)
            .Select(pair => pair.current)
            .ToArray();
        var changeIntervals = changes.Zip(changes.Skip(1), (previous, current) =>
                (current.MonotonicNanoseconds - previous.MonotonicNanoseconds) / 1_000_000d)
            .Where(interval => interval > 0)
            .ToArray();

        var lost = 0;
        var duplicates = 0;
        foreach (var (previous, current) in valid.Zip(valid.Skip(1)))
        {
            var difference = current.Sequence - previous.Sequence;
            if (difference == 0 || difference < 0)
                duplicates++;
            else if (difference > 1)
                lost += checked((int)(difference - 1));
        }

        double? mean = intervals.Length == 0 ? null : intervals.Average();
        double? p95 = intervals.Length == 0 ? null : Percentile(intervals, 0.95);
        var polling = mean is not null &&
                      p95 is not null &&
                      mean <= 180 &&
                      p95 <= 250 &&
                      lost == 0 &&
                      duplicates == 0
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Fail;
        double? likelyRefresh = changeIntervals.Length == 0
            ? null
            : Median(changeIntervals);
        var refresh = likelyRefresh is null
            ? DiagnosticStatus.Unverified
            : likelyRefresh <= 250 && changes.Length >= 3
                ? DiagnosticStatus.Pass
                : likelyRefresh >= 750 && changes.Length >= 2
                    ? DiagnosticStatus.Fail
                    : DiagnosticStatus.Unverified;

        return new SensorDiagnosticSummary(
            samples.Count,
            targetIntervalMilliseconds,
            mean,
            p95,
            intervals.Length == 0 ? null : intervals.Max(),
            lost,
            duplicates,
            changes.Length,
            LongestRepeatedRun(valid),
            likelyRefresh,
            polling,
            refresh);
    }

    public static double Percentile(IReadOnlyList<double> values, double probability)
    {
        if (values.Count == 0)
            throw new ArgumentException("Percentile requires values.", nameof(values));
        if (!double.IsFinite(probability) || probability is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(probability));
        var ordered = values.Order().ToArray();
        var position = (ordered.Length - 1) * probability;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        if (lower == upper)
            return ordered[lower];
        var fraction = position - lower;
        return ordered[lower] + (ordered[upper] - ordered[lower]) * fraction;
    }

    private static int LongestRepeatedRun(VoltageSample[] samples)
    {
        if (samples.Length == 0)
            return 0;
        var current = 1;
        var longest = 1;
        for (var index = 1; index < samples.Length; index++)
        {
            if (samples[index].VoltageV == samples[index - 1].VoltageV)
            {
                current++;
                longest = Math.Max(longest, current);
            }
            else
            {
                current = 1;
            }
        }
        return longest;
    }

    private static double Median(IReadOnlyList<double> values)
    {
        var ordered = values.Order().ToArray();
        return ordered.Length % 2 == 0
            ? (ordered[ordered.Length / 2 - 1] + ordered[ordered.Length / 2]) / 2
            : ordered[ordered.Length / 2];
    }
}
