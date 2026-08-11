using CurveAlign.Calculation.Engine;

namespace CurveAlign.Cloud.Tests.Support;

public sealed class CalculationActionDeadlineCriticalSupport
{
    private static readonly DateTimeOffset IssuedAt =
        new(2026, 8, 9, 19, 46, 11, TimeSpan.Zero);

    public void MeasurementDeadlineIncludesPlannedSamplingAndSixtySeconds()
    {
        var decision = Measure(
            settleMilliseconds: 500,
            sampleIntervalMilliseconds: 100,
            sampleCount: 16);

        Assert.Equal(
            IssuedAt.AddMilliseconds(62_000),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                decision,
                IssuedAt));
    }

    public void MeasurementUsesSampleCountMinusOneIntervals()
    {
        var decision = Measure(
            settleMilliseconds: 1_000,
            sampleIntervalMilliseconds: 2_000,
            sampleCount: 90);

        Assert.Equal(
            IssuedAt.AddMilliseconds(239_000),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                decision,
                IssuedAt));
    }

    public void UserDecisionDeadlineIsExactlyTenMinutes()
    {
        var decision = new AwaitUserDecisionDecision(
            "ca1:7",
            7,
            new DecisionProgress("voltage_limit_decision", 90),
            "continue_voltage_limit_round",
            1_150_000,
            1_143_750);

        Assert.Equal(
            IssuedAt.AddMinutes(10),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                decision,
                IssuedAt));
        Assert.Equal(
            600_000,
            CalculationActionDeadlinePolicy.MaximumActionLifetimeMilliseconds);
    }

    public void InvalidMeasurementTimingIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                Measure(500, 100, 0),
                IssuedAt));
    }

    private static MeasureVoltageWindowDecision Measure(
        int settleMilliseconds,
        int sampleIntervalMilliseconds,
        int sampleCount) => new(
            "ca1:2",
            2,
            new DecisionProgress("alignment", 50),
            new Dictionary<int, int> { [0] = -10 },
            5_225,
            0,
            0,
            settleMilliseconds,
            sampleIntervalMilliseconds,
            sampleCount,
            true);
}
