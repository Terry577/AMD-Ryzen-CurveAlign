// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

public sealed partial class CalculationEngine
{
    private CalculationTransition IssueNext(EngineState state)
    {
        if (state.PendingMeasure is not null || state.PendingUserDecision)
            throw new InvalidOperationException("The engine already has a pending decision.");

        return state.Stage switch
        {
            EngineStage.ZeroOffsetBaseline => IssueZeroBaseline(state),
            EngineStage.RankingBaseline => IssueRankingBaseline(state),
            EngineStage.AlignmentSearch => IssueAlignment(state),
            EngineStage.CurveSweep => IssueContribution(state),
            EngineStage.VoltageLimitAlignedStart => IssueVoltageLimitAlignedStart(state),
            EngineStage.VoltageLimitSearch => IssueVoltageLimitSearch(state),
            EngineStage.AwaitingVoltageLimitDecision => IssueVoltageLimitUserDecision(state),
            EngineStage.Completed => Complete(state),
            EngineStage.Aborted => throw new InvalidOperationException("Aborted state has no next decision."),
            _ => throw new InvalidOperationException("Unknown engine state."),
        };
    }

    private static CalculationTransition IssueMeasure(
        EngineState state,
        IReadOnlyDictionary<int, int> offsets,
        int physicalCoreId,
        int? fmaxMhz = null)
    {
        var core = state.Ranking.Single(item => item.PhysicalCoreId == physicalCoreId);
        var normalizedOffsets = offsets.OrderBy(pair => pair.Key).ToDictionary();
        ValidateGeneratedOffsets(state, normalizedOffsets);
        var token = NextToken(state);
        var actualFmax = fmaxMhz ?? state.EffectiveFmaxMhz;
        StandardFmaxPolicy.ValidateFmax(actualFmax);
        state.PendingMeasure = new PendingMeasureState
        {
            Token = token,
            Offsets = normalizedOffsets,
            FmaxMhz = actualFmax,
            PhysicalCoreId = physicalCoreId,
            LogicalProcessorId = core.LogicalProcessorIds[0],
        };
        var progress = Progress(state, physicalCoreId, normalizedOffsets[physicalCoreId]);
        var decision = new MeasureVoltageWindowDecision(
            token,
            state.Sequence,
            progress,
            CopyOffsets(normalizedOffsets),
            actualFmax,
            physicalCoreId,
            core.LogicalProcessorIds[0],
            state.Request.Settings.SettleMilliseconds,
            state.Request.Settings.SampleIntervalMilliseconds,
            SampleCount(state.Request.Settings),
            state.Request.Settings.UseLightWorkload);
        return new CalculationTransition(Serialize(state), decision);
    }

    private static void ConsumeVoltageEvidence(
        EngineState state,
        VoltageWindowEvidence evidence)
    {
        var pending = state.PendingMeasure ??
            throw new EngineEvidenceException("unexpected_voltage_evidence");
        if (!string.Equals(evidence.Token, pending.Token, StringComparison.Ordinal))
            throw new EngineEvidenceException("decision_token_mismatch");
        if (evidence.PhysicalCoreId != pending.PhysicalCoreId ||
            evidence.LogicalProcessorId != pending.LogicalProcessorId)
        {
            throw new EngineEvidenceException("measurement_core_mismatch");
        }
        if (!OffsetsEqual(evidence.ActualOffsets, pending.Offsets))
            throw new EngineEvidenceException("offset_readback_mismatch");
        if (pending.FmaxMhz is int expectedFmax)
        {
            if (evidence.ActualFmaxMhz is not int actualFmax)
                throw new EngineEvidenceException("fmax_readback_mismatch");
            try
            {
                StandardFmaxPolicy.ValidateFmax(actualFmax);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new EngineEvidenceException("fmax_readback_mismatch");
            }
            if (actualFmax != expectedFmax)
                throw new EngineEvidenceException("fmax_readback_mismatch");
            if (state.Stage == EngineStage.CurveSweep)
            {
                var contribution = state.Contribution ??
                    throw new EngineEvidenceException("contribution_state_missing");
                contribution.ActualFmaxMhz = actualFmax;
            }
        }
        state.FmaxVerified = true;
        var expectedSamples = SampleCount(state.Request.Settings);
        if (evidence.Samples.Count != expectedSamples)
            throw new EngineEvidenceException("sample_count_mismatch");
        _ = MeasurementMath.Calculate(
            evidence.Samples,
            state.Request.Settings.MinimumValidSamples,
            state.Request.Settings.MaximumStandardDeviationMicrovolts);

        state.PendingMeasure = null;
        switch (state.Stage)
        {
            case EngineStage.ZeroOffsetBaseline:
                ConsumeZeroBaseline(state, evidence);
                break;
            case EngineStage.RankingBaseline:
                ConsumeRankingBaseline(state, evidence);
                break;
            case EngineStage.AlignmentSearch:
                ConsumeAlignment(state, evidence);
                break;
            case EngineStage.CurveSweep:
                ConsumeContribution(state, evidence);
                break;
            case EngineStage.VoltageLimitAlignedStart:
                ConsumeVoltageLimitAlignedStart(state, evidence);
                break;
            case EngineStage.VoltageLimitSearch:
                ConsumeVoltageLimitSearch(state, evidence);
                break;
            default:
                throw new EngineEvidenceException("voltage_evidence_not_allowed_for_stage");
        }
    }

    private static void ConsumeUserDecision(EngineState state, UserDecisionEvidence evidence)
    {
        if (state.Stage != EngineStage.AwaitingVoltageLimitDecision ||
            !state.PendingUserDecision)
        {
            throw new EngineEvidenceException("unexpected_user_decision");
        }
        var expectedToken = $"ca1:{state.Sequence}";
        if (!string.Equals(evidence.Token, expectedToken, StringComparison.Ordinal))
            throw new EngineEvidenceException("decision_token_mismatch");
        state.PendingUserDecision = false;
        if (!evidence.ContinueRequested)
        {
            if (state.Request.MeasureCurveSweep)
                StartContribution(state);
            else
                state.Stage = EngineStage.Completed;
            return;
        }
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        foreach (var ccdId in limit.TargetsMicrovolts.Keys.ToArray())
            limit.TargetsMicrovolts[ccdId] = MeasurementMath.FollowingTarget(
                limit.TargetsMicrovolts[ccdId]);
        limit.RoundNumber++;
        limit.SearchCcdIndex = 0;
        limit.SearchCoreIndex = 0;
        limit.InheritedStart = null;
        limit.Search = null;
        limit.CurrentRoundProfiles.Clear();
        state.Stage = EngineStage.VoltageLimitSearch;
    }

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
        var result = BuildResult(state);
        var decision = new CompleteDecision(
            token,
            state.Sequence,
            new DecisionProgress("complete", 100),
            result,
            CopyOffsets(state.InitialOffsets),
            result.ResultCode is null ? state.RestoreFmaxMhz : state.Request.InitialHardware.FmaxMhz);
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
            state.Request.InitialHardware.FmaxMhz);
        return new CalculationTransition(Serialize(state), decision);
    }

    private static bool OffsetsEqual(
        IReadOnlyDictionary<int, int> actual,
        Dictionary<int, int> expected) =>
        actual.Count == expected.Count &&
        actual.All(pair => expected.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private static void ValidateGeneratedOffsets(
        EngineState state,
        IReadOnlyDictionary<int, int> offsets)
    {
        var expected = state.Ranking.Select(core => core.PhysicalCoreId).Order().ToArray();
        if (!offsets.Keys.Order().SequenceEqual(expected))
            throw new InvalidOperationException("Generated offsets do not cover the topology.");
        var minimum = state.Stage == EngineStage.CurveSweep
            ? MinimumContributionOffset
            : state.Request.Settings.MinimumOffset;
        if (offsets.Values.Any(offset => offset < minimum || offset > 0))
            throw new InvalidOperationException("Generated offsets exceed the active safety range.");
    }

    private static DecisionProgress Progress(
        EngineState state,
        int? physicalCoreId = null,
        int? currentOffset = null,
        long? referenceMicrovolts = null,
        string? resultStatus = null)
    {
        var coreCount = state.Ranking.Count;
        var (code, progress) = state.Stage switch
        {
            EngineStage.ZeroOffsetBaseline => ("zero_offset_baseline", 5d + state.CcdIndex * 5d),
            EngineStage.RankingBaseline => ("ranking_baseline", 12d + 23d * state.CoreIndex / coreCount),
            EngineStage.AlignmentSearch => ("alignment", 35d + 40d * state.AlignmentResults.Count / coreCount),
            EngineStage.CurveSweep => ("curve_sweep", ContributionProgress(state)),
            EngineStage.VoltageLimitAlignedStart => ("voltage_limit_aligned_start", 76d),
            EngineStage.VoltageLimitSearch => ("voltage_limit", 80d),
            EngineStage.AwaitingVoltageLimitDecision => ("voltage_limit_decision", 90d),
            EngineStage.Completed => ("complete", 100d),
            _ => ("abort", 100d),
        };
        return new DecisionProgress(
            code,
            Math.Clamp(progress, 0, 99.9),
            state.CcdIndex,
            physicalCoreId,
            currentOffset,
            referenceMicrovolts,
            resultStatus);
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
}
