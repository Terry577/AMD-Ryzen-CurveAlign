using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public sealed partial class AlignmentEngine
{
    public Func<double, double, CancellationToken, Task<bool>>? TargetDecisionAsync { get; set; }

    private async Task<IReadOnlyList<VoltageProfileResult>> RunVoltageLimitTestAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<CoreAlignmentResult> alignmentResults,
        IReadOnlyList<int> physicalCoreIds,
        IReadOnlyList<CcdAlignmentResult> ccdResults,
        List<VoltageProfileResult> alignedStartingProfiles,
        CancellationToken cancellationToken)
    {
        var alignmentOffsets = alignmentResults.ToDictionary(
            result => result.PhysicalCoreId,
            result => result.CalculatedOffset);
        var alignmentByCore = alignmentResults.ToDictionary(
            result => result.PhysicalCoreId);
        var startingVoltages = alignmentResults.ToDictionary(
            result => result.PhysicalCoreId,
            result => result.MeasuredVoltageV);
        var profiles = new List<VoltageProfileResult>();
        var states = new List<VoltageLimitCcdState>(ccdResults.Count);

        foreach (var ccd in ccdResults.OrderBy(result => result.CcdId))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ccdRanking = ranking
                .Where(core => core.CcdId == ccd.CcdId)
                .OrderBy(core => core.Rank)
                .ToArray();
            var referenceCore = ccdRanking.First(core =>
                core.PhysicalCoreId == ccd.ReferenceCoreId);
            var alignedStartingProfile = await MeasureAlignedStartingProfileAsync(
                ccdRanking,
                alignmentByCore,
                alignmentOffsets,
                referenceCore,
                ccd.CcdId,
                cancellationToken);
            alignedStartingProfiles.Add(alignedStartingProfile);
            states.Add(new VoltageLimitCcdState(
                ccd.CcdId,
                ccdRanking,
                alignedStartingProfile,
                VoltageProfiles.NextLowerTarget(
                    alignedStartingProfile.TargetVoltageV),
                startingVoltages));
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var state in states)
            {
                var profile = await MeasureTargetProfileAsync(
                    state.Ranking,
                    physicalCoreIds,
                    alignmentOffsets,
                    state.PreviousProfile,
                    state.TargetVoltageV,
                    state.CcdId,
                    state.StartingVoltages,
                    cancellationToken);
                state.PreviousProfile = profile;
                state.StartingVoltages = null;
                state.Exhausted =
                    profile.Results.All(result => result.Offset == _algorithm.MinimumOffset);
                profiles.Add(profile);
                Emit("voltage_profile_completed",
                    ("ccd_id", state.CcdId),
                    ("profile", profile));
                if (state.Exhausted)
                    Emit("voltage_limit_test_exhausted",
                        ("ccd_id", state.CcdId),
                        ("target_voltage_v", state.TargetVoltageV));
            }

            Emit("voltage_limit_round_completed",
                ("ccd_count", states.Count),
                ("completed_targets", states.ToDictionary(
                    state => state.CcdId,
                    state => state.TargetVoltageV)),
                ("all_ccds_exhausted", states.All(state => state.Exhausted)));
            if (states.All(state => state.Exhausted))
                break;

            var representativeCompleted = states[0].TargetVoltageV;
            var representativeNext =
                VoltageProfiles.FollowingTarget(representativeCompleted);
            if (TargetDecisionAsync is null ||
                !await TargetDecisionAsync(
                    representativeCompleted,
                    representativeNext,
                    cancellationToken))
            {
                foreach (var state in states)
                    Emit("voltage_limit_test_stopped",
                        ("ccd_id", state.CcdId),
                        ("completed_target_voltage_v", state.TargetVoltageV),
                        ("next_target_voltage_v",
                            VoltageProfiles.FollowingTarget(state.TargetVoltageV)));
                break;
            }
            foreach (var state in states)
                state.TargetVoltageV =
                    VoltageProfiles.FollowingTarget(state.TargetVoltageV);
        }
        return profiles;
    }

    private List<VoltageProfileResult> CreateZeroOffsetProfiles(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<ZeroOffsetBaselineResult> baselines)
    {
        var profiles = new List<VoltageProfileResult>(baselines.Count);
        foreach (var baseline in baselines.OrderBy(item => item.CcdId))
        {
            var defaultVoltage = baseline.Measurement.RepresentativeVoltageV;
            var results = ranking
                .Where(core => core.CcdId == baseline.CcdId)
                .OrderBy(core => core.Rank)
                .Select(core =>
                {
                    var isMeasured =
                        core.PhysicalCoreId == baseline.PhysicalCoreId;
                    return new VoltageProfileCoreResult(
                        core.PhysicalCoreId,
                        0,
                        isMeasured ? defaultVoltage : null,
                        defaultVoltage,
                        isMeasured ? 0 : null,
                        MatchStatus.Matched,
                        isMeasured
                            ? [baseline.Measurement]
                            : []);
                })
                .ToArray();
            var profile = new VoltageProfileResult(
                defaultVoltage,
                true,
                results,
                baseline.CompletedAtUtc)
            {
                CcdId = baseline.CcdId,
            };
            profiles.Add(profile);
            Emit("voltage_profile_completed",
                ("ccd_id", baseline.CcdId),
                ("profile", profile));
        }
        return profiles;
    }

    private async Task<VoltageProfileResult> MeasureAlignedStartingProfileAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyDictionary<int, CoreAlignmentResult> alignmentByCore,
        IReadOnlyDictionary<int, int> alignmentOffsets,
        RankedCore referenceCore,
        int ccdId,
        CancellationToken cancellationToken)
    {
        Emit("voltage_limit_aligned_start_started",
            ("ccd_id", ccdId),
            ("offsets", alignmentOffsets));
        await WriteAndVerifyAsync(alignmentOffsets, cancellationToken);
        await _workload.StartAsync(referenceCore.LogicalCpuIds[0], cancellationToken);
        await WaitAsync(_algorithm.SettleTime, cancellationToken);
        var referenceMeasurement = await MeasureBaselineAsync(
            referenceCore.PhysicalCoreId,
            cancellationToken);
        var referenceVoltage = referenceMeasurement.RepresentativeVoltageV;
        var results = ranking.Select(core =>
        {
            var alignment = alignmentByCore[core.PhysicalCoreId];
            var measured = core.PhysicalCoreId == referenceCore.PhysicalCoreId
                ? referenceVoltage
                : alignment.MeasuredVoltageV;
            return new VoltageProfileCoreResult(
                core.PhysicalCoreId,
                alignmentOffsets[core.PhysicalCoreId],
                measured,
                referenceVoltage,
                measured - referenceVoltage,
                alignment.Status,
                core.PhysicalCoreId == referenceCore.PhysicalCoreId
                    ? [referenceMeasurement]
                    : []);
        }).ToArray();
        var profile = new VoltageProfileResult(
            referenceVoltage,
            false,
            results,
            DateTimeOffset.UtcNow)
        {
            CcdId = ccdId,
        };
        Emit("voltage_limit_aligned_start_completed",
            ("ccd_id", ccdId),
            ("target_voltage_v", referenceVoltage),
            ("offsets", alignmentOffsets),
            ("profile", profile));
        return profile;
    }

    private sealed class VoltageLimitCcdState(
        int ccdId,
        IReadOnlyList<RankedCore> ranking,
        VoltageProfileResult previousProfile,
        double targetVoltageV,
        IReadOnlyDictionary<int, double>? startingVoltages)
    {
        public int CcdId { get; } = ccdId;
        public IReadOnlyList<RankedCore> Ranking { get; } = ranking;
        public VoltageProfileResult PreviousProfile { get; set; } = previousProfile;
        public double TargetVoltageV { get; set; } = targetVoltageV;
        public IReadOnlyDictionary<int, double>? StartingVoltages { get; set; } =
            startingVoltages;
        public bool Exhausted { get; set; }
    }

    private async Task<VoltageProfileResult> MeasureTargetProfileAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<int> physicalCoreIds,
        IReadOnlyDictionary<int, int> defaultOffsets,
        VoltageProfileResult previousProfile,
        double targetVoltage,
        int ccdId,
        IReadOnlyDictionary<int, double>? startingVoltages,
        CancellationToken cancellationToken)
    {
        var previousByCore = previousProfile.Results.ToDictionary(
            result => result.PhysicalCoreId);
        var floorLayout = physicalCoreIds.ToDictionary(
            id => id,
            id => defaultOffsets[id]);
        foreach (var core in ranking)
            floorLayout[core.PhysicalCoreId] = _algorithm.MinimumOffset;
        Emit("voltage_profile_started",
            ("ccd_id", ccdId),
            ("target_voltage_v", targetVoltage),
            ("offsets", floorLayout));
        await WriteAndVerifyAsync(floorLayout, cancellationToken);
        var results = new List<VoltageProfileCoreResult>();
        int? inheritedStart = null;
        for (var index = 0; index < ranking.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var core = ranking[index];
            var previous = previousByCore[core.PhysicalCoreId];
            var ownStart = Math.Max(_algorithm.MinimumOffset, previous.Offset - 1);
            var useInherited = inheritedStart is not null;
            var result = await SearchTargetProfileCoreAsync(
                core,
                floorLayout,
                previous,
                targetVoltage,
                inheritedStart ?? ownStart,
                previous.Offset,
                useInherited,
                startingVoltages is null
                    ? previous.MeasuredVoltageV
                    : startingVoltages[core.PhysicalCoreId],
                cancellationToken);
            results.Add(result);
            inheritedStart = result.Offset;
            Emit("voltage_profile_core_completed",
                ("ccd_id", ccdId),
                ("target_voltage_v", targetVoltage),
                ("core_id", result.PhysicalCoreId),
                ("result_offset", result.Offset),
                ("measured_voltage_v", result.MeasuredVoltageV),
                ("status", StatusValue(result.Status)),
                ("completed_cores", index + 1),
                ("total_cores", ranking.Count));
        }
        return new VoltageProfileResult(
            targetVoltage,
            false,
            results,
            DateTimeOffset.UtcNow)
        {
            CcdId = ccdId,
        };
    }

    private async Task<VoltageProfileCoreResult> SearchTargetProfileCoreAsync(
        RankedCore core,
        IReadOnlyDictionary<int, int> floorLayout,
        VoltageProfileCoreResult previous,
        double targetVoltage,
        int startOffset,
        int fallbackOffset,
        bool inheritedStart,
        double? previousVoltage,
        CancellationToken cancellationToken)
    {
        var minimum = _algorithm.MinimumOffset;
        if (previous.Offset <= minimum)
            return new VoltageProfileCoreResult(
                core.PhysicalCoreId,
                previous.Offset,
                previousVoltage,
                targetVoltage,
                previousVoltage - targetVoltage,
                MatchStatus.LimitReached,
                []);

        var measurements = new List<CandidateMeasurement>();
        var selectedOffset = previous.Offset;
        var selectedVoltage = previousVoltage;
        var selectedStatus = MatchStatus.NearestMatch;
        var previousOffset = previous.Offset;
        var priorVoltage = previousVoltage;
        var lastAppliedOffset = previous.Offset;
        await _workload.StartAsync(core.LogicalCpuIds[0], cancellationToken);
        var offsets = Limits.CandidateOffsets(minimum, startOffset).ToList();
        var offsetIndex = 0;
        var inheritedShortcut = inheritedStart && startOffset != fallbackOffset;
        while (offsetIndex < offsets.Count)
        {
            var offset = offsets[offsetIndex++];
            cancellationToken.ThrowIfCancellationRequested();
            Emit("profile_candidate_started",
                ("ccd_id", core.CcdId),
                ("target_voltage_v", targetVoltage),
                ("core_id", core.PhysicalCoreId),
                ("offset", offset));
            var layout = floorLayout.ToDictionary(pair => pair.Key, pair => pair.Value);
            layout[core.PhysicalCoreId] = offset;
            await WriteAndVerifyAsync(layout, cancellationToken);
            lastAppliedOffset = offset;
            await WaitAsync(_algorithm.SettleTime, cancellationToken);
            var measurement = await MeasureCandidateAsync(
                core.PhysicalCoreId,
                offset,
                targetVoltage,
                cancellationToken);
            measurements.Add(measurement);
            var voltage = measurement.RepresentativeVoltageV;
            if (inheritedShortcut && measurements.Count == 1 &&
                voltage < targetVoltage - _algorithm.VoltageToleranceV)
            {
                Emit("profile_inherited_start_rejected",
                    ("core_id", core.PhysicalCoreId),
                    ("inherited_offset", startOffset),
                    ("fallback_offset", fallbackOffset),
                    ("measured_voltage_v", voltage),
                    ("target_voltage_v", targetVoltage));
                offsets = Limits.CandidateOffsets(minimum, fallbackOffset).ToList();
                offsetIndex = 0;
                inheritedShortcut = false;
                previousOffset = previous.Offset;
                priorVoltage = previousVoltage;
                selectedOffset = previous.Offset;
                selectedVoltage = previousVoltage;
                continue;
            }
            if (Matching.IsVoltageMatch(voltage, targetVoltage, _algorithm.VoltageToleranceV))
            {
                selectedOffset = offset;
                selectedVoltage = voltage;
                selectedStatus = MatchStatus.Matched;
                break;
            }
            if (voltage < targetVoltage)
            {
                var currentError = Matching.VoltageError(voltage, targetVoltage);
                var previousError = priorVoltage is null
                    ? double.PositiveInfinity
                    : Matching.VoltageError(priorVoltage.Value, targetVoltage);
                if (previousError <= currentError)
                {
                    selectedOffset = previousOffset;
                    selectedVoltage = priorVoltage;
                }
                else
                {
                    selectedOffset = offset;
                    selectedVoltage = voltage;
                }
                selectedStatus = MatchStatus.NearestMatch;
                break;
            }
            selectedOffset = offset;
            selectedVoltage = voltage;
            previousOffset = offset;
            priorVoltage = voltage;
            if (offset == minimum)
            {
                selectedStatus = MatchStatus.LimitReached;
                break;
            }
        }

        if (selectedOffset != lastAppliedOffset)
        {
            var layout = floorLayout.ToDictionary(pair => pair.Key, pair => pair.Value);
            layout[core.PhysicalCoreId] = selectedOffset;
            await WriteAndVerifyAsync(layout, cancellationToken);
            await WaitAsync(_algorithm.SettleTime, cancellationToken);
        }
        return new VoltageProfileCoreResult(
            core.PhysicalCoreId,
            selectedOffset,
            selectedVoltage,
            targetVoltage,
            selectedVoltage - targetVoltage,
            selectedStatus,
            measurements);
    }
}
