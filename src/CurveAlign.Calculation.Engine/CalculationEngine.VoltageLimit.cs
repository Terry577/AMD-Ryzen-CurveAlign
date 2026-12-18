// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

public sealed partial class CalculationEngine
{
    private CalculationTransition IssueVoltageLimitAlignedStart(EngineState state)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        if (limit.AlignedStartCcdIndex >= state.Request.Cpu.CcdCount)
        {
            foreach (var ccdResult in state.CcdResults.Values.OrderBy(item => item.CcdId))
            {
                var profile = limit.PreviousProfiles[ccdResult.CcdId];
                limit.TargetsMicrovolts[ccdResult.CcdId] =
                    MeasurementMath.NextLowerTarget(profile.TargetMicrovolts);
            }
            limit.SearchCcdIndex = 0;
            limit.SearchCoreIndex = 0;
            limit.RoundNumber = 0;
            state.Stage = EngineStage.VoltageLimitSearch;
            return IssueVoltageLimitSearch(state);
        }
        var ccdId = limit.AlignedStartCcdIndex;
        var ccd = state.CcdResults[ccdId];
        var offsets = AlignmentOffsets(state);
        state.CcdIndex = ccdId;
        return IssueMeasure(state, offsets, ccd.ReferenceCoreId);
    }

    private static void ConsumeVoltageLimitAlignedStart(
        EngineState state,
        VoltageWindowEvidence evidence)
    {
        if (!AccumulateStableWindow(state, evidence.Samples))
            return;
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        var ccdId = limit.AlignedStartCcdIndex;
        var ccd = state.CcdResults[ccdId];
        var offsets = AlignmentOffsets(state);
        var referenceMeasurement = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            offsets[evidence.PhysicalCoreId],
            0,
            TakeStableSamples(state));
        var referenceVoltage = referenceMeasurement.RepresentativeMicrovolts;
        var results = CcdRanking(state, ccdId).Select(core =>
        {
            var alignment = state.AlignmentResults[core.PhysicalCoreId];
            var measured = core.PhysicalCoreId == ccd.ReferenceCoreId
                ? referenceVoltage
                : alignment.MeasuredMicrovolts;
            return new VoltageProfileCoreState
            {
                PhysicalCoreId = core.PhysicalCoreId,
                Offset = offsets[core.PhysicalCoreId],
                MeasuredMicrovolts = measured,
                TargetMicrovolts = referenceVoltage,
                Status = alignment.Status,
                Measurements = core.PhysicalCoreId == ccd.ReferenceCoreId
                    ? [referenceMeasurement]
                    : [],
            };
        }).ToList();
        limit.PreviousProfiles[ccdId] = new VoltageProfileState
        {
            CcdId = ccdId,
            TargetMicrovolts = checked((long)Math.Round(
                referenceVoltage,
                MidpointRounding.AwayFromZero)),
            IsDefaultProfile = false,
            Results = results,
        };
        state.VoltageProfiles.Add(new ArchivedVoltageProfileState
        {
            Round = 0,
            IsAlignedStartingProfile = true,
            Profile = CloneProfile(limit.PreviousProfiles[ccdId]),
        });
        limit.AlignedStartCcdIndex++;
    }

    private CalculationTransition IssueVoltageLimitSearch(EngineState state)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        while (limit.SearchCcdIndex < state.Request.Cpu.CcdCount)
        {
            var ccdId = limit.SearchCcdIndex;
            state.CcdIndex = ccdId;
            var ranking = CcdRanking(state, ccdId);
            if (!limit.CurrentRoundProfiles.TryGetValue(ccdId, out var profile))
            {
                profile = new VoltageProfileState
                {
                    CcdId = ccdId,
                    TargetMicrovolts = limit.TargetsMicrovolts[ccdId],
                    IsDefaultProfile = false,
                    Results = [],
                };
                limit.CurrentRoundProfiles[ccdId] = profile;
            }
            if (limit.SearchCoreIndex >= ranking.Count)
            {
                limit.PreviousProfiles[ccdId] = profile;
                limit.SearchCcdIndex++;
                limit.SearchCoreIndex = 0;
                limit.InheritedStart = null;
                limit.Search = null;
                continue;
            }

            var core = ranking[limit.SearchCoreIndex];
            var previous = limit.PreviousProfiles[ccdId].Results.Single(
                result => result.PhysicalCoreId == core.PhysicalCoreId);
            if (previous.Offset <= state.Request.Settings.MinimumOffset)
            {
                var previousVoltage = limit.RoundNumber == 0
                    ? limit.StartingVoltages[core.PhysicalCoreId]
                    : previous.MeasuredMicrovolts;
                profile.Results.Add(new VoltageProfileCoreState
                {
                    PhysicalCoreId = core.PhysicalCoreId,
                    Offset = previous.Offset,
                    MeasuredMicrovolts = previousVoltage,
                    TargetMicrovolts = limit.TargetsMicrovolts[ccdId],
                    Status = "limit_reached",
                    Measurements = [],
                });
                limit.InheritedStart = previous.Offset;
                limit.SearchCoreIndex++;
                continue;
            }

            limit.Search ??= CreateVoltageProfileSearch(state, core, previous);
            var search = limit.Search;
            if (search.CandidateIndex >= search.CandidateOffsets.Count)
                throw new InvalidOperationException("Voltage profile search exhausted.");
            var offset = search.CandidateOffsets[search.CandidateIndex];
            var layout = VoltageProfileFloorLayout(state, ccdId);
            layout[core.PhysicalCoreId] = offset;
            return IssueMeasure(state, layout, core.PhysicalCoreId);
        }

        CompleteVoltageLimitRound(state);
        return IssueNext(state);
    }

    private static void ConsumeVoltageLimitSearch(
        EngineState state,
        VoltageWindowEvidence evidence)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        var search = limit.Search ??
            throw new EngineEvidenceException("voltage_limit_search_state_missing");
        var offset = search.CandidateOffsets[search.CandidateIndex++];
        var measurement = BuildMeasurement(
            state,
            evidence.PhysicalCoreId,
            offset,
            search.TargetMicrovolts,
            evidence.Samples);
        search.Measurements.Add(measurement);
        var voltage = measurement.RepresentativeMicrovolts;
        var tolerance = state.Request.Settings.VoltageToleranceMicrovolts;
        var selected = false;

        if (search.InheritedShortcut && search.Measurements.Count == 1 &&
            voltage < search.TargetMicrovolts - tolerance)
        {
            search.CandidateOffsets = CandidateOffsets(
                state.Request.Settings.MinimumOffset,
                search.FallbackOffset);
            search.CandidateIndex = 0;
            search.InheritedShortcut = false;
            search.PreviousOffset = search.FallbackOffset;
            var previous = limit.PreviousProfiles[search.CcdId].Results.Single(
                result => result.PhysicalCoreId == search.PhysicalCoreId);
            search.PriorVoltage = limit.RoundNumber == 0
                ? limit.StartingVoltages[search.PhysicalCoreId]
                : previous.MeasuredMicrovolts;
            search.SelectedOffset = search.FallbackOffset;
            search.SelectedVoltage = search.PriorVoltage;
            return;
        }
        if (MeasurementMath.IsVoltageMatch(voltage, search.TargetMicrovolts, tolerance))
        {
            search.SelectedOffset = offset;
            search.SelectedVoltage = voltage;
            search.SelectedStatus = "matched";
            selected = true;
        }
        else if (voltage < search.TargetMicrovolts)
        {
            var currentError = Math.Abs(voltage - search.TargetMicrovolts);
            var previousError = search.PriorVoltage is null
                ? double.PositiveInfinity
                : Math.Abs(search.PriorVoltage.Value - search.TargetMicrovolts);
            if (previousError <= currentError)
            {
                search.SelectedOffset = search.PreviousOffset;
                search.SelectedVoltage = search.PriorVoltage;
            }
            else
            {
                search.SelectedOffset = offset;
                search.SelectedVoltage = voltage;
            }
            search.SelectedStatus = "nearest_match";
            selected = true;
        }
        else
        {
            search.SelectedOffset = offset;
            search.SelectedVoltage = voltage;
            search.PreviousOffset = offset;
            search.PriorVoltage = voltage;
            if (offset == state.Request.Settings.MinimumOffset)
            {
                search.SelectedStatus = "limit_reached";
                selected = true;
            }
        }

        if (!selected)
            return;
        var profile = limit.CurrentRoundProfiles[search.CcdId];
        profile.Results.Add(new VoltageProfileCoreState
        {
            PhysicalCoreId = search.PhysicalCoreId,
            Offset = search.SelectedOffset,
            MeasuredMicrovolts = search.SelectedVoltage,
            TargetMicrovolts = search.TargetMicrovolts,
            Status = search.SelectedStatus,
            Measurements = search.Measurements.ToList(),
        });
        limit.InheritedStart = search.SelectedOffset;
        limit.Search = null;
        limit.SearchCoreIndex++;
    }

    private static VoltageProfileSearchState CreateVoltageProfileSearch(
        EngineState state,
        CalculationCore core,
        VoltageProfileCoreState previous)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        var ownStart = Math.Max(
            state.Request.Settings.MinimumOffset,
            previous.Offset - 1);
        var start = limit.InheritedStart ?? ownStart;
        var priorVoltage = limit.RoundNumber == 0
            ? limit.StartingVoltages[core.PhysicalCoreId]
            : previous.MeasuredMicrovolts;
        return new VoltageProfileSearchState
        {
            PhysicalCoreId = core.PhysicalCoreId,
            CcdId = core.CcdId,
            TargetMicrovolts = limit.TargetsMicrovolts[core.CcdId],
            StartOffset = start,
            FallbackOffset = previous.Offset,
            InheritedShortcut = limit.InheritedStart is not null && start != previous.Offset,
            PreviousOffset = previous.Offset,
            PriorVoltage = priorVoltage,
            SelectedOffset = previous.Offset,
            SelectedVoltage = priorVoltage,
            CandidateOffsets = CandidateOffsets(state.Request.Settings.MinimumOffset, start),
        };
    }

    private static Dictionary<int, int> AlignmentOffsets(EngineState state) =>
        state.AlignmentResults.OrderBy(pair => pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Offset);

    private static Dictionary<int, int> VoltageProfileFloorLayout(
        EngineState state,
        int ccdId)
    {
        var layout = AlignmentOffsets(state);
        foreach (var core in state.Ranking.Where(core => core.CcdId == ccdId))
            layout[core.PhysicalCoreId] = state.Request.Settings.MinimumOffset;
        return layout;
    }

    private static void CompleteVoltageLimitRound(EngineState state)
    {
        var limit = state.VoltageLimit ?? throw new InvalidOperationException();
        var combined = AlignmentOffsets(state);
        foreach (var profile in limit.CurrentRoundProfiles.Values)
        {
            foreach (var result in profile.Results)
                combined[result.PhysicalCoreId] = result.Offset;
        }
        foreach (var profile in limit.CurrentRoundProfiles.Values.OrderBy(profile => profile.CcdId))
        {
            state.VoltageProfiles.Add(new ArchivedVoltageProfileState
            {
                Round = limit.RoundNumber + 1,
                IsAlignedStartingProfile = false,
                Profile = CloneProfile(profile),
            });
        }
        state.Configurations.Add(new ConfigurationState
        {
            ConfigurationId = $"voltage-limit-{limit.RoundNumber + 1}",
            Source = "voltage_limit",
            Offsets = combined,
            FmaxMhz = state.EffectiveFmaxMhz,
            TargetMicrovoltsByCcd = limit.TargetsMicrovolts.ToDictionary(),
        });
        var exhausted = limit.CurrentRoundProfiles.Values
            .SelectMany(profile => profile.Results)
            .All(result => result.Offset == state.Request.Settings.MinimumOffset);
        if (exhausted && state.Request.MeasureCurveSweep)
            StartContribution(state);
        else
            state.Stage = exhausted
                ? EngineStage.Completed
                : EngineStage.AwaitingVoltageLimitDecision;
    }

    private static VoltageProfileState CloneProfile(VoltageProfileState profile) => new()
    {
        CcdId = profile.CcdId,
        TargetMicrovolts = profile.TargetMicrovolts,
        IsDefaultProfile = profile.IsDefaultProfile,
        Results = profile.Results.Select(result => new VoltageProfileCoreState
        {
            PhysicalCoreId = result.PhysicalCoreId,
            Offset = result.Offset,
            MeasuredMicrovolts = result.MeasuredMicrovolts,
            TargetMicrovolts = result.TargetMicrovolts,
            Status = result.Status,
            Measurements = result.Measurements.ToList(),
        }).ToList(),
    };
}
