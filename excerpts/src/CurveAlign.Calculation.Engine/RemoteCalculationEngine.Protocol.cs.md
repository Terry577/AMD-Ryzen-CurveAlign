# `src/CurveAlign.Calculation.Engine/RemoteCalculationEngine.Protocol.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static CalculationTransition IssueVoltageLimitUserDecision(EngineState state)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        var completed = limit.TargetsMicrovolts[0];
        var next = MeasurementMath.FollowingTarget(completed);
        var token = NextToken(state);
        state.PendingUserDecision = true;
        var decision = new AwaitUserDecisionDecision(
            token,
            state.Sequence,
            Progress(state),
            "continue_voltage_limit_round",
            completed,
            next);
        return new CalculationTransition(Serialize(state), decision);
    }

    private static CalculationTransition Complete(EngineState state)
    {
        var token = NextToken(state);
        var decision = new CompleteDecision(
            token,
            state.Sequence,
            new DecisionProgress("complete", 100),
            BuildResult(state),
            CopyOffsets(state.InitialOffsets),
            state.RestoreFmaxMhz);
        return new CalculationTransition(Serialize(state), decision);
    }

    private static CalculationTransition Abort(EngineState state, string reasonCode)
    {
        state.PendingMeasure = null;
        state.PendingUserDecision = false;
        state.Stage = EngineStage.Aborted;
        var token = NextToken(state);
        var decision = new AbortDecision(
            token,
            state.Sequence,
            new DecisionProgress("abort", 100),
            reasonCode,
            CopyOffsets(state.InitialOffsets),
            state.RestoreFmaxMhz);
        return new CalculationTransition(Serialize(state), decision);
    }

    private static double ContributionProgress(EngineState state)
    {
        var contribution = state.Contribution;
        if (contribution is null)
            return 75;
        var total = contribution.FmaxValuesMhz.Count * 4 * state.Request.Cpu.CcdCount;
        var done = contribution.FmaxIndex * 4 * state.Request.Cpu.CcdCount +
                   contribution.PhaseIndex * state.Request.Cpu.CcdCount +
                   contribution.TargetCcdIndex;
        return 75d + 24d * done / total;
    }

    private static MeasurementState BuildMeasurement(
        EngineState state,
        int physicalCoreId,
        int offset,
        double referenceMicrovolts,
        IReadOnlyList<RawVoltageSample> samples)
    {
        var statistics = MeasurementMath.Calculate(
            samples,
            state.Request.Settings.MinimumValidSamples,
            state.Request.Settings.MaximumStandardDeviationMicrovolts);
        var ccd = state.Ranking.Single(core => core.PhysicalCoreId == physicalCoreId).CcdId;
        return new MeasurementState
        {
            PhysicalCoreId = physicalCoreId,
            CcdId = ccd,
            Offset = offset,
            RepresentativeMicrovolts = statistics.TrimmedMeanMicrovolts,
            ReferenceMicrovolts = referenceMicrovolts,
            Statistics = statistics,
            Samples = samples.ToList(),
        };
    }

    private static bool AccumulateStableWindow(
        EngineState state,
        IReadOnlyList<RawVoltageSample> samples)
    {
        state.StableSamples.AddRange(samples);
        state.StableWindowIndex++;
        return state.StableWindowIndex >= 2;
    }

    private static List<RawVoltageSample> TakeStableSamples(EngineState state)
    {
        var result = state.StableSamples.ToList();
        state.StableSamples.Clear();
        state.StableWindowIndex = 0;
        return result;
    }
```
