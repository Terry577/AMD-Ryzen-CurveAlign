# `tests/CurveAlign.Calculation.Engine.Tests/RemoteCalculationEngineTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static CalculationTransition RunToTerminal(
        CalculationStartRequest request,
        Func<MeasureVoltageWindowDecision, int> voltage)
    {
        var engine = new RemoteCalculationEngine();
        var clock = new SampleClock();
        return ContinueToTerminal(engine, engine.Start(request), clock, voltage);
    }

    private static CalculationTransition AdvanceUntilPrompt(
        RemoteCalculationEngine engine,
        CalculationTransition transition,
        SampleClock clock)
    {
        for (var guard = 0; guard < 1_000; guard++)
        {
            if (transition.Decision is AwaitUserDecisionDecision)
                return transition;
            var measure = Assert.IsType<MeasureVoltageWindowDecision>(transition.Decision);
            var baseVoltage = measure.PhysicalCoreId == 0 ? 1_200_000 : 1_250_000;
            transition = engine.Advance(
                transition.State,
                clock.Evidence(
                    measure,
                    _ => baseVoltage + measure.Offsets[measure.PhysicalCoreId] * 50_000));
        }
        throw new InvalidOperationException("Engine did not reach a voltage-limit prompt.");
    }
```
