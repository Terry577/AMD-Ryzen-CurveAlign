// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

public sealed partial class CalculationEngine
{
    public const string AllZeroAlignmentResultCode =
        "fmax_unreachable_all_zero";

    private static CalculationResult BuildResult(EngineState state) => new(
        state.Request.SessionId,
        CalculationAlgorithm.Version,
        state.Request.Mode,
        state.EffectiveFmaxMhz,
        state.CcdResults.Values
            .OrderBy(result => result.CcdId)
            .Select(result => new CcdCalculationResult(
                result.CcdId,
                result.ReferenceCoreId,
                result.ReferenceMicrovolts,
                result.Ranking.ToArray()))
            .ToArray(),
        state.AlignmentResults.Values
            .OrderBy(result => result.CcdId)
            .ThenBy(result => result.Rank)
            .Select(ToPublic)
            .ToArray(),
        state.Configurations.Select(configuration => new CalculatedConfiguration(
                configuration.ConfigurationId,
                configuration.Source,
                CopyOffsets(configuration.Offsets),
                configuration.FmaxMhz,
                configuration.TargetMicrovoltsByCcd.ToDictionary()))
            .ToArray(),
        state.ZeroBaselines.Values
            .OrderBy(result => result.CcdId)
            .Select(ToPublic)
            .ToArray(),
        state.RankingBaselines.Values
            .OrderBy(result => result.CcdId)
            .ThenBy(result => result.PhysicalCoreId)
            .Select(ToPublic)
            .ToArray(),
        state.ContributionCheckpoints.Select(checkpoint =>
                new ContributionCheckpointResult(
                    checkpoint.FmaxMhz,
                    checkpoint.Phase,
                    checkpoint.RequestedOffsetDelta,
                    CopyOffsets(checkpoint.Offsets),
                    checkpoint.Measurements.Select(ToPublic).ToArray()))
            .ToArray(),
        state.VoltageProfiles
            .OrderBy(profile => profile.Round)
            .ThenBy(profile => profile.Profile.CcdId)
            .Select(profile => new VoltageLimitProfileResult(
                profile.Round,
                profile.Profile.CcdId,
                profile.Profile.TargetMicrovolts,
                profile.Profile.IsDefaultProfile,
                profile.IsAlignedStartingProfile,
                profile.Profile.Results.Select(result =>
                    new VoltageLimitCoreResult(
                        result.PhysicalCoreId,
                        result.Offset,
                        result.MeasuredMicrovolts,
                        result.TargetMicrovolts,
                        result.Status,
                        result.Measurements.Select(ToPublic).ToArray()))
                    .ToArray()))
            .ToArray(),
        ResultCode(state));

    private static string? ResultCode(EngineState state)
    {
        var finalAlignment = state.Configurations.SingleOrDefault(
            configuration => string.Equals(
                configuration.Source,
                "final_alignment",
                StringComparison.Ordinal));
        return finalAlignment is not null &&
               finalAlignment.Offsets.Count > 0 &&
               finalAlignment.Offsets.Values.All(offset => offset == 0)
            ? AllZeroAlignmentResultCode
            : null;
    }

    private static MeasurementResult ToPublic(MeasurementState measurement) => new(
        measurement.PhysicalCoreId,
        measurement.CcdId,
        measurement.Offset,
        measurement.RepresentativeMicrovolts,
        measurement.ReferenceMicrovolts,
        Math.Abs(measurement.RepresentativeMicrovolts - measurement.ReferenceMicrovolts),
        measurement.Statistics,
        measurement.Samples.ToArray());

    private static CoreCalculationResult ToPublic(CoreResultState result) => new(
        result.PhysicalCoreId,
        result.CcdId,
        result.Rank,
        result.IsGoldCore,
        result.IsSilverCore,
        result.Offset,
        result.MeasuredMicrovolts,
        result.ReferenceMicrovolts,
        result.Status,
        result.Measurements.Select(ToPublic).ToArray());
}
