// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

public sealed partial class CalculationEngine
{
    private static readonly string[] ContributionPhases =
    [
        "zero_offset",
        "aligned",
        "aligned_minus_4",
        "aligned_minus_8",
    ];

    private static CalculationTransition IssueContribution(EngineState state)
    {
        var contribution = state.Contribution ?? throw new InvalidOperationException();
        if (contribution.FmaxIndex >= contribution.FmaxValuesMhz.Count)
        {
            state.Stage = EngineStage.Completed;
            return Complete(state);
        }
        var phase = ContributionPhases[contribution.PhaseIndex];
        var ccdId = contribution.TargetCcdIndex;
        var target = state.CcdResults[ccdId];
        var offsets = ContributionOffsets(state, phase);
        state.CcdIndex = ccdId;
        return IssueMeasure(
            state,
            offsets,
            target.ReferenceCoreId,
            contribution.FmaxValuesMhz[contribution.FmaxIndex]);
    }

    private static void ConsumeContribution(EngineState state, VoltageWindowEvidence evidence)
    {
        if (!AccumulateStableWindow(state, evidence.Samples))
            return;
        var contribution = state.Contribution ?? throw new InvalidOperationException();
        var phase = ContributionPhases[contribution.PhaseIndex];
        var offsets = ContributionOffsets(state, phase);
        var reference = phase == "zero_offset"
            ? 0
            : state.CcdResults[contribution.TargetCcdIndex].ReferenceMicrovolts;
        var measurement = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            offsets[evidence.PhysicalCoreId],
            reference,
            TakeStableSamples(state));
        contribution.PhaseMeasurements.Add(measurement);
        contribution.TargetCcdIndex++;
        if (contribution.TargetCcdIndex < state.Request.Cpu.CcdCount)
            return;

        state.ContributionCheckpoints.Add(new ContributionCheckpointState
        {
            FmaxMhz = contribution.ActualFmaxMhz ??
                throw new InvalidOperationException(
                    "Contribution FMax read-back is missing."),
            Phase = phase,
            RequestedOffsetDelta = ContributionDelta(phase),
            Offsets = offsets,
            Measurements = contribution.PhaseMeasurements.ToList(),
        });
        contribution.PhaseMeasurements.Clear();
        contribution.TargetCcdIndex = 0;
        contribution.PhaseIndex++;
        if (contribution.PhaseIndex < ContributionPhases.Length)
            return;
        contribution.PhaseIndex = 0;
        contribution.FmaxIndex++;
        contribution.ActualFmaxMhz = null;
    }

    private static Dictionary<int, int> ContributionOffsets(
        EngineState state,
        string phase)
    {
        var aligned = state.AlignmentResults.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Offset);
        var delta = ContributionDelta(phase);
        var offsets = phase == "zero_offset"
            ? aligned.Keys.ToDictionary(id => id, _ => 0)
            : aligned.ToDictionary(
                pair => pair.Key,
                pair => Math.Clamp(
                    checked(pair.Value + delta),
                    MinimumContributionOffset,
                    0));
        if (offsets.Values.Any(offset => offset < MinimumContributionOffset || offset > 0))
            throw new InvalidOperationException("Contribution offset exceeds its dedicated range.");
        return offsets;
    }

    private static int ContributionDelta(string phase) => phase switch
    {
        "zero_offset" => 0,
        "aligned" => 0,
        "aligned_minus_4" => -4,
        "aligned_minus_8" => -8,
        _ => throw new InvalidOperationException("Unknown contribution phase."),
    };
}
