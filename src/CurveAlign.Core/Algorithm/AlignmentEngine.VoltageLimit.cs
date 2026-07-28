using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public sealed partial class AlignmentEngine
{
    public Func<double, double, CancellationToken, Task<bool>>? TargetDecisionAsync { get; set; }

    private async Task<IReadOnlyList<VoltageProfileResult>> RunVoltageLimitTestAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<CoreAlignmentResult> alignmentResults,
        IReadOnlyList<int> physicalCoreIds,
        RankedCore referenceCore,
        CancellationToken cancellationToken)
    {
        var defaultOffsets = alignmentResults.ToDictionary(
            result => result.PhysicalCoreId,
            result => result.CalculatedOffset);
        Emit("default_profile_started", ("offsets", defaultOffsets));
        await WriteAndVerifyAsync(defaultOffsets, cancellationToken);
        await _workload.StartAsync(referenceCore.LogicalCpuIds[0], cancellationToken);
        await WaitAsync(_algorithm.SettleTime, cancellationToken);
        var defaultMeasurement = await MeasureBaselineAsync(
            referenceCore.PhysicalCoreId,
            cancellationToken);
        var defaultVoltage = defaultMeasurement.RepresentativeVoltageV;
        var alignmentByCore = alignmentResults.ToDictionary(result => result.PhysicalCoreId);
        var defaultResults = ranking.Select(core =>
        {
            var alignment = alignmentByCore[core.PhysicalCoreId];
            var measured = core.PhysicalCoreId == referenceCore.PhysicalCoreId
                ? defaultVoltage
                : alignment.MeasuredVoltageV;
            return new VoltageProfileCoreResult(
                core.PhysicalCoreId,
                defaultOffsets[core.PhysicalCoreId],
                measured,
                defaultVoltage,
                measured - defaultVoltage,
                alignment.Status,
                core.PhysicalCoreId == referenceCore.PhysicalCoreId
                    ? [defaultMeasurement]
                    : []);
        }).ToArray();
        var defaultProfile = new VoltageProfileResult(
            defaultVoltage,
            true,
            defaultResults,
            DateTimeOffset.UtcNow);
        var profiles = new List<VoltageProfileResult> { defaultProfile };
        Emit("voltage_profile_completed", ("profile", defaultProfile));

        var target = VoltageProfiles.NextLowerTarget(defaultVoltage);
        var previous = defaultProfile;
        IReadOnlyDictionary<int, double>? startingVoltages = alignmentResults.ToDictionary(
            result => result.PhysicalCoreId,
            result => result.MeasuredVoltageV);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var profile = await MeasureTargetProfileAsync(
                ranking,
                physicalCoreIds,
                previous,
                target,
                startingVoltages,
                cancellationToken);
            startingVoltages = null;
            profiles.Add(profile);
            Emit("voltage_profile_completed", ("profile", profile));
            if (profile.Results.All(result => result.Offset == _algorithm.MinimumOffset))
            {
                Emit("voltage_limit_test_exhausted", ("target_voltage_v", target));
                break;
            }
            var next = VoltageProfiles.FollowingTarget(target);
            if (TargetDecisionAsync is null ||
                !await TargetDecisionAsync(target, next, cancellationToken))
            {
                Emit("voltage_limit_test_stopped",
                    ("completed_target_voltage_v", target),
                    ("next_target_voltage_v", next));
                break;
            }
            previous = profile;
            target = next;
        }
        return profiles;
    }

    private async Task<VoltageProfileResult> MeasureTargetProfileAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<int> physicalCoreIds,
        VoltageProfileResult previousProfile,
        double targetVoltage,
        IReadOnlyDictionary<int, double>? startingVoltages,
        CancellationToken cancellationToken)
    {
        var previousByCore = previousProfile.Results.ToDictionary(
            result => result.PhysicalCoreId);
        var floorLayout = physicalCoreIds.ToDictionary(id => id, _ => _algorithm.MinimumOffset);
        Emit("voltage_profile_started",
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
                physicalCoreIds,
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
                ("target_voltage_v", targetVoltage),
                ("core_id", result.PhysicalCoreId),
                ("result_offset", result.Offset),
                ("measured_voltage_v", result.MeasuredVoltageV),
                ("status", StatusValue(result.Status)),
                ("completed_cores", index + 1),
                ("total_cores", ranking.Count));
        }
        return new VoltageProfileResult(targetVoltage, false, results, DateTimeOffset.UtcNow);
    }

    private async Task<VoltageProfileCoreResult> SearchTargetProfileCoreAsync(
        RankedCore core,
        IReadOnlyList<int> physicalCoreIds,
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
                ("target_voltage_v", targetVoltage),
                ("core_id", core.PhysicalCoreId),
                ("offset", offset));
            var layout = physicalCoreIds.ToDictionary(id => id, _ => minimum);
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
            var layout = physicalCoreIds.ToDictionary(id => id, _ => minimum);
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
