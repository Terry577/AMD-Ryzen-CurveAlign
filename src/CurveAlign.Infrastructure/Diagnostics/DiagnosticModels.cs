// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Infrastructure.Diagnostics;

public enum DiagnosticStatus
{
    Pass,
    Fail,
    Unverified,
    NotTested,
}

public sealed record SensorDiagnosticSummary(
    int TotalSamples,
    double TargetIntervalMilliseconds,
    double? MeanIntervalMilliseconds,
    double? P95IntervalMilliseconds,
    double? MaximumIntervalMilliseconds,
    int LostSequenceCount,
    int DuplicateSequenceCount,
    int ValueChangeCount,
    int LongestRepeatedValueRun,
    double? LikelyRefreshIntervalMilliseconds,
    DiagnosticStatus PollingStatus,
    DiagnosticStatus RefreshStatus);

public static class DiagnosticReporting
{
    public static DiagnosticStatus Conclusion(
        IReadOnlyDictionary<string, DiagnosticStatus> checks,
        IReadOnlyCollection<string> criticalChecks)
    {
        if (criticalChecks.Any(name => !checks.ContainsKey(name)))
            return DiagnosticStatus.NotTested;
        var statuses = criticalChecks.Select(name => checks[name]).ToArray();
        if (statuses.Any(status => status == DiagnosticStatus.Fail))
            return DiagnosticStatus.Fail;
        return statuses.All(status => status == DiagnosticStatus.Pass)
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Unverified;
    }
}
