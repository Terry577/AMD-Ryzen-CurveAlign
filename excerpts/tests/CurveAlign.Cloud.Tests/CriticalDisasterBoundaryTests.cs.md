# `tests/CurveAlign.Cloud.Tests/CriticalDisasterBoundaryTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void ActionDeadlinesBoundSamplingAndUserDecisionWindows()
    {
        var deadlines = new CalculationActionDeadlineCriticalSupport();
        deadlines.MeasurementDeadlineIncludesPlannedSamplingAndSixtySeconds();
        deadlines.MeasurementUsesSampleCountMinusOneIntervals();
        deadlines.UserDecisionDeadlineIsExactlyTenMinutes();
        deadlines.InvalidMeasurementTimingIsRejected();
    }

    public async Task TimeoutOrphanAndLateCallbackProduceOneSafeTerminalState()
    {
        var timeout = new CalculationEvidenceTimeoutTests();
        await timeout.PartialEvidenceStateIsNeverOverwrittenByTimeout();
        await timeout.LateEvidenceIsRejectedWhileUserCancellationRemainsAllowed();
        await new OrphanCalculationReconciliationTests()
            .MainOrphanRejectsLateNodeCallbackAndRollsBackEverything();
    }
```
