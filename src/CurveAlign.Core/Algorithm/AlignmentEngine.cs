using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public sealed record AlignmentEvent(
    string Name,
    IReadOnlyDictionary<string, object?> Data);

public sealed class AlignmentEngine
{
    private readonly ICurveOptimizerBackend _backend;
    private readonly IVoltageProvider _voltageProvider;
    private readonly IWorkloadController _workload;
    private readonly ICoreRankingProvider _rankingProvider;
    private readonly CpuInfo _cpuInfo;
    private readonly AlgorithmSettings _algorithm;
    private readonly SamplingSettings _sampling;
    private readonly IFrequencyLimitBackend? _fmaxBackend;
    private readonly int? _targetFmaxMhz;
    private readonly Func<TimeSpan, CancellationToken, Task>? _settleOverride;

    public AlignmentEngine(
        ICurveOptimizerBackend backend,
        IVoltageProvider voltageProvider,
        IWorkloadController workload,
        ICoreRankingProvider rankingProvider,
        CpuInfo cpuInfo,
        AlgorithmSettings? algorithm = null,
        SamplingSettings? sampling = null,
        IFrequencyLimitBackend? fmaxBackend = null,
        int? targetFmaxMhz = null,
        Func<TimeSpan, CancellationToken, Task>? settleOverride = null)
    {
        _backend = backend;
        _voltageProvider = voltageProvider;
        _workload = workload;
        _rankingProvider = rankingProvider;
        _cpuInfo = cpuInfo;
        _algorithm = algorithm ?? new AlgorithmSettings();
        _sampling = sampling ?? new SamplingSettings();
        _fmaxBackend = fmaxBackend;
        _targetFmaxMhz = targetFmaxMhz is null ? null : Limits.ValidateFmax(targetFmaxMhz.Value);
        _settleOverride = settleOverride;
        _algorithm.Validate();
        _sampling.Validate();
        if (_targetFmaxMhz is not null && _fmaxBackend is null)
            throw new ArgumentException("An FMax backend is required for a target FMax.");
    }

    public SessionStateMachine StateMachine { get; } = new();
    public event EventHandler<AlignmentEvent>? EventEmitted;

    public Func<double, double, CancellationToken, Task<bool>>? TargetDecisionAsync { get; set; }

    public async Task<AlignmentSessionResult> RunAsync(
        string sensorId,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        var results = new List<CoreAlignmentResult>();
        var ranking = new List<RankedCore>();
        var profiles = new List<VoltageProfileResult>();
        RankedCore? referenceCore = null;
        var referenceVoltage = double.NaN;
        var providerInitialized = false;
        var cancelled = false;
        var restoredToZero = false;
        var restoredFmax = _targetFmaxMhz is null;
        int? originalFmax = null;
        int? testFmax = null;
        var fmaxRestoreRequired = false;
        Exception? primaryError = null;
        Exception? restoreError = null;
        Exception? fmaxRestoreError = null;
        Exception? cleanupError = null;

        Transition(SessionState.Preflight);
        try
        {
            var topology = await _backend.GetEnabledCoreMappingAsync(cancellationToken);
            Transition(SessionState.SavingInitialState);
            var initialOffsets = await _backend.GetOffsetsAsync(cancellationToken);
            Limits.ValidateOffsets(initialOffsets);
            if (!initialOffsets.Keys.Order().SequenceEqual(topology.PhysicalCoreIds))
                throw new BackendException("Backend did not return every physical core offset.");

            if (_targetFmaxMhz is not null)
            {
                originalFmax = Limits.ValidateFmax(
                    await _fmaxBackend!.GetFmaxAsync(cancellationToken));
                testFmax = _targetFmaxMhz;
                Emit("fmax_saved",
                    ("original_fmax_mhz", originalFmax),
                    ("target_fmax_mhz", testFmax));
                if (testFmax != originalFmax)
                {
                    fmaxRestoreRequired = true;
                    await _fmaxBackend.SetFmaxAsync(testFmax.Value, cancellationToken);
                    var applied = Limits.ValidateFmax(
                        await _fmaxBackend.GetFmaxAsync(cancellationToken));
                    if (applied != testFmax)
                        throw new BackendException(
                            $"FMax write verification expected {testFmax} MHz but read {applied} MHz.");
                }
                Emit("fmax_applied",
                    ("original_fmax_mhz", originalFmax),
                    ("target_fmax_mhz", testFmax));
            }

            Transition(SessionState.ResettingToZero);
            await WriteAndVerifyAsync(
                topology.PhysicalCoreIds.ToDictionary(id => id, _ => 0),
                cancellationToken);

            Transition(SessionState.StartingSensor);
            await _voltageProvider.InitializeAsync(cancellationToken);
            providerInitialized = true;
            await _voltageProvider.SelectSensorAsync(sensorId, cancellationToken);
            Transition(SessionState.CalibratingSensor);

            ranking = ValidateRanking(
                await _rankingProvider.GetRankedPhysicalCoresAsync(cancellationToken),
                topology.PhysicalCoreIds).ToList();
            Transition(SessionState.RankingCores);
            Transition(SessionState.StartingWorkload);
            await _workload.StartAsync(ranking[0].LogicalCpuIds[0], cancellationToken);
            Emit("workload_started");
            Transition(SessionState.MeasuringReference);

            var baselines = new Dictionary<int, CandidateMeasurement>();
            for (var index = 0; index < ranking.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var core = ranking[index];
                await _workload.StartAsync(core.LogicalCpuIds[0], cancellationToken);
                Emit("core_started",
                    ("core_id", core.PhysicalCoreId),
                    ("rank", core.Rank),
                    ("total_cores", ranking.Count));
                Emit("candidate_started",
                    ("core_id", core.PhysicalCoreId),
                    ("offset", 0),
                    ("reference_voltage_v", 0d));
                var baselineLayout = topology.PhysicalCoreIds.ToDictionary(
                    id => id,
                    _ => _algorithm.MinimumOffset);
                baselineLayout[core.PhysicalCoreId] = 0;
                await WriteAndVerifyAsync(baselineLayout, cancellationToken);
                await WaitAsync(_algorithm.SettleTime, cancellationToken);
                var measurement = await MeasureBaselineAsync(core.PhysicalCoreId, cancellationToken);
                baselines[core.PhysicalCoreId] = measurement;
                Emit("baseline_completed",
                    ("core_id", core.PhysicalCoreId),
                    ("voltage_v", measurement.RepresentativeVoltageV),
                    ("scanned_cores", index + 1),
                    ("total_cores", ranking.Count));
            }

            referenceCore = SelectReferenceCore(ranking, baselines, _algorithm.VoltageToleranceV);
            var inputRanks = ranking.ToDictionary(core => core.PhysicalCoreId, core => core.Rank);
            if (_algorithm.UseMeasuredRanking)
            {
                ranking = RankByMeasuredVoltage(ranking, baselines).ToList();
                referenceCore = ranking[0];
                Emit("ranking_updated",
                    ("ranking", ranking.Select(core => core.PhysicalCoreId).ToArray()),
                    ("baseline_voltages", baselines.ToDictionary(
                        pair => pair.Key,
                        pair => pair.Value.RepresentativeVoltageV)),
                    ("source", "measured_voltage"));
            }

            var referenceMeasurement = WithReference(
                baselines[referenceCore.PhysicalCoreId],
                baselines[referenceCore.PhysicalCoreId].RepresentativeVoltageV);
            referenceVoltage = referenceMeasurement.RepresentativeVoltageV;
            Emit("reference_selected",
                ("core_id", referenceCore.PhysicalCoreId),
                ("voltage_v", referenceVoltage),
                ("original_rank", inputRanks[referenceCore.PhysicalCoreId]),
                ("measurement_windows", 2),
                ("sample_count", referenceMeasurement.Statistics.SampleCount),
                ("estimator", "10_percent_trimmed_mean"));
            Transition(SessionState.SavingResult);

            var inheritedStart = 0;
            for (var index = 0; index < ranking.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var core = ranking[index];
                Emit("core_started",
                    ("core_id", core.PhysicalCoreId),
                    ("rank", core.Rank),
                    ("total_cores", ranking.Count));
                CoreAlignmentResult result;
                if (core.PhysicalCoreId == referenceCore.PhysicalCoreId)
                {
                    result = ZeroOffsetResult(core, referenceMeasurement);
                }
                else
                {
                    await _workload.StartAsync(core.LogicalCpuIds[0], cancellationToken);
                    Transition(SessionState.TestingCore);
                    result = await AlignCoreAsync(
                        core,
                        topology.PhysicalCoreIds,
                        referenceVoltage,
                        _algorithm.UseMeasuredRanking ? inheritedStart : 0,
                        cancellationToken);
                    Transition(SessionState.SavingResult);
                }

                if (_algorithm.UseMeasuredRanking)
                    inheritedStart = result.CalculatedOffset;
                results.Add(result);
                Emit("core_completed",
                    ("core_id", core.PhysicalCoreId),
                    ("result_offset", result.CalculatedOffset),
                    ("status", StatusValue(result.Status)),
                    ("measured_voltage_v", result.MeasuredVoltageV),
                    ("reference_voltage_v", result.ReferenceVoltageV),
                    ("voltage_delta_v", result.VoltageDeltaV),
                    ("completed_cores", index + 1),
                    ("total_cores", ranking.Count));
            }

            if (_algorithm.EnableVoltageLimitTest)
                profiles.AddRange(await RunVoltageLimitTestAsync(
                    ranking,
                    results,
                    topology.PhysicalCoreIds,
                    referenceCore,
                    cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
        }
        catch (Exception exception)
        {
            primaryError = exception;
        }
        finally
        {
            try
            {
                await _workload.StopAsync(CancellationToken.None);
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }

            if (StateMachine.State is not (
                SessionState.RestoringZero or
                SessionState.Completed or
                SessionState.Cancelled or
                SessionState.Failed))
                Transition(SessionState.RestoringZero);
            Emit("restore_started");
            try
            {
                var restore = await HardwareRecovery.RestoreAllCoresToZeroAsync(_backend);
                restoredToZero = restore.Success;
                if (!restore.Success)
                    restoreError = new BackendException(
                        restore.Error ?? "Unknown CO restoration failure.");
            }
            catch (Exception exception)
            {
                restoreError = exception;
            }

            if (originalFmax is not null && _fmaxBackend is not null)
            {
                Emit("fmax_restore_started",
                    ("original_fmax_mhz", originalFmax),
                    ("target_fmax_mhz", testFmax));
                try
                {
                    if (fmaxRestoreRequired)
                    {
                        var result = await HardwareRecovery.RestoreFmaxAsync(
                            _fmaxBackend,
                            originalFmax.Value);
                        restoredFmax = result.Success;
                        if (!result.Success)
                            fmaxRestoreError = new BackendException(
                                result.Error ?? "Unknown FMax restoration failure.");
                    }
                    else
                    {
                        var current = Limits.ValidateFmax(
                            await _fmaxBackend.GetFmaxAsync(CancellationToken.None));
                        if (current == originalFmax)
                        {
                            restoredFmax = true;
                        }
                        else
                        {
                            var result = await HardwareRecovery.RestoreFmaxAsync(
                                _fmaxBackend,
                                originalFmax.Value);
                            restoredFmax = result.Success;
                            if (!restoredFmax)
                                fmaxRestoreError = new BackendException(
                                    result.Error ?? "Unknown FMax restoration failure.");
                        }
                    }
                }
                catch (Exception exception)
                {
                    fmaxRestoreError = exception;
                }
                Emit("fmax_restore_completed",
                    ("success", restoredFmax),
                    ("original_fmax_mhz", originalFmax));
            }

            if (providerInitialized)
            {
                try
                {
                    await _voltageProvider.DisposeAsync();
                }
                catch (Exception exception)
                {
                    cleanupError ??= exception;
                }
            }
            Emit("restore_completed", ("success", restoredToZero));
        }

        if (restoreError is not null || fmaxRestoreError is not null)
        {
            Transition(SessionState.Failed);
            var failures = new List<string>();
            if (restoreError is not null)
                failures.Add("all-core CO=0");
            if (fmaxRestoreError is not null)
                failures.Add($"FMax={originalFmax} MHz");
            throw new BackendException(
                $"Failed to restore session hardware state: {string.Join(", ", failures)}.",
                restoreError ?? fmaxRestoreError);
        }
        if (primaryError is not null)
        {
            Transition(SessionState.Failed);
            throw primaryError;
        }
        if (cleanupError is not null)
        {
            Transition(SessionState.Failed);
            throw cleanupError;
        }

        if (cancelled)
        {
            Transition(SessionState.Cancelled);
        }
        else
        {
            Transition(SessionState.Exporting);
            Transition(SessionState.Completed);
        }
        return new AlignmentSessionResult(
            sessionId,
            _cpuInfo,
            started,
            DateTimeOffset.UtcNow,
            referenceCore?.PhysicalCoreId ?? -1,
            referenceVoltage,
            results,
            cancelled ? "cancelled" : "completed",
            sensorId,
            ranking.Select(core => core.PhysicalCoreId).ToArray(),
            restoredToZero,
            originalFmax,
            testFmax,
            restoredFmax,
            profiles);
    }

    private async Task<CoreAlignmentResult> AlignCoreAsync(
        RankedCore core,
        IReadOnlyList<int> physicalCoreIds,
        double referenceVoltage,
        int startOffset,
        CancellationToken cancellationToken)
    {
        var measurements = new List<CandidateMeasurement>();
        var searchMeasurements = new List<CandidateMeasurement>();
        CandidateMeasurement? selected = null;
        var status = MatchStatus.Failed;
        var offsets = Limits.CandidateOffsets(_algorithm.MinimumOffset, startOffset).ToList();
        var offsetIndex = 0;
        var inheritedStartActive = startOffset < 0;
        while (offsetIndex < offsets.Count)
        {
            var offset = offsets[offsetIndex++];
            cancellationToken.ThrowIfCancellationRequested();
            Emit("candidate_started",
                ("core_id", core.PhysicalCoreId),
                ("offset", offset),
                ("reference_voltage_v", referenceVoltage));
            if (inheritedStartActive && measurements.Count == 0)
                Emit("inherited_start_used",
                    ("core_id", core.PhysicalCoreId),
                    ("inherited_offset", startOffset));
            Transition(SessionState.ApplyingCandidate);
            var layout = physicalCoreIds.ToDictionary(id => id, _ => _algorithm.MinimumOffset);
            layout[core.PhysicalCoreId] = offset;
            await WriteAndVerifyAsync(layout, cancellationToken);
            Transition(SessionState.Settling);
            await WaitAsync(_algorithm.SettleTime, cancellationToken);
            Transition(SessionState.Sampling);
            var measurement = await MeasureCandidateAsync(
                core.PhysicalCoreId,
                offset,
                referenceVoltage,
                cancellationToken);
            measurements.Add(measurement);
            searchMeasurements.Add(measurement);
            Transition(SessionState.Evaluating);

            if (searchMeasurements.Count == 1 && inheritedStartActive &&
                measurement.RepresentativeVoltageV <
                referenceVoltage - _algorithm.VoltageToleranceV)
            {
                Emit("inherited_start_reversed",
                    ("core_id", core.PhysicalCoreId),
                    ("inherited_offset", startOffset),
                    ("measured_voltage_v", measurement.RepresentativeVoltageV),
                    ("reference_voltage_v", referenceVoltage));
                offsets = Enumerable.Range(startOffset + 1, -startOffset).ToList();
                offsetIndex = 0;
                inheritedStartActive = false;
                continue;
            }
            if (offset == 0 &&
                measurement.RepresentativeVoltageV <
                referenceVoltage - _algorithm.VoltageToleranceV)
            {
                selected = measurement;
                status = MatchStatus.MeasurementUnstable;
                break;
            }
            if (Matching.IsVoltageMatch(
                    measurement.RepresentativeVoltageV,
                    referenceVoltage,
                    _algorithm.VoltageToleranceV))
            {
                selected = measurement;
                status = MatchStatus.Matched;
                break;
            }
            if (searchMeasurements.Count >= 2 &&
                Matching.CrossedReference(
                    searchMeasurements[^2].RepresentativeVoltageV,
                    measurement.RepresentativeVoltageV,
                    referenceVoltage))
            {
                selected = Matching.SelectNearest(searchMeasurements[^2], measurement);
                status = MatchStatus.NearestMatch;
                break;
            }
            if (offset == _algorithm.MinimumOffset)
            {
                selected = measurement.RepresentativeVoltageV >
                    referenceVoltage + _algorithm.VoltageToleranceV
                    ? measurement
                    : searchMeasurements
                        .OrderBy(item => item.AbsoluteErrorV)
                        .ThenByDescending(item => item.Offset)
                        .First();
                status = measurement.RepresentativeVoltageV >
                    referenceVoltage + _algorithm.VoltageToleranceV
                    ? MatchStatus.LimitReached
                    : MatchStatus.NearestMatch;
                break;
            }
        }

        if (selected is null)
            throw new InvalidOperationException("Alignment search exhausted without a result.");
        return new CoreAlignmentResult(
            core.PhysicalCoreId,
            core.LogicalCpuIds,
            core.Rank,
            core.IsGoldCore,
            core.IsSilverCore,
            selected.Offset,
            selected.RepresentativeVoltageV,
            selected.ReferenceVoltageV,
            selected.RepresentativeVoltageV - selected.ReferenceVoltageV,
            status == MatchStatus.Matched,
            status,
            measurements);
    }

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

    private async Task<CandidateMeasurement> MeasureCandidateAsync(
        int physicalCoreId,
        int offset,
        double referenceVoltage,
        CancellationToken cancellationToken)
    {
        var sampleCount = Math.Max(
            _algorithm.MinimumValidSamples,
            (int)Math.Ceiling(_algorithm.SampleWindow.TotalSeconds /
                              _sampling.TargetInterval.TotalSeconds) + 1);
        VoltageStatistics? statistics = null;
        IReadOnlyList<VoltageSample> samples = [];
        for (var attempt = 0; attempt <= _algorithm.MeasurementRetryCount; attempt++)
        {
            var discarded = await _voltageProvider.PrepareMeasurementWindowAsync(cancellationToken);
            if (discarded != 0)
                Emit("stale_samples_discarded", ("count", discarded));
            var collected = new List<VoltageSample>(sampleCount);
            for (var sampleIndex = 0; sampleIndex < sampleCount; sampleIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RequireWorkload();
                var sample = await _voltageProvider.ReadVoltageAsync(cancellationToken);
                collected.Add(sample);
                Emit("voltage_updated",
                    ("core_id", physicalCoreId),
                    ("offset", offset),
                    ("voltage_v", sample.VoltageV),
                    ("reference_voltage_v", referenceVoltage),
                    ("sample_count", sampleIndex + 1),
                    ("required_samples", sampleCount));
            }
            samples = collected;
            try
            {
                statistics = Sampling.Calculate(
                    samples,
                    _algorithm.MinimumValidSamples,
                    _algorithm.MaximumSampleStandardDeviationV);
                break;
            }
            catch (MeasurementUnstableException) when (attempt < _algorithm.MeasurementRetryCount)
            {
                await WaitAsync(_algorithm.SettleTime, cancellationToken);
            }
        }
        if (statistics is null || samples.Count == 0)
            throw new InvalidOperationException("Measurement retry loop ended without statistics.");
        var representative = statistics.TrimmedMeanV;
        return new CandidateMeasurement(
            physicalCoreId,
            offset,
            representative,
            referenceVoltage,
            Matching.VoltageError(representative, referenceVoltage),
            statistics,
            samples[^1].WallTimeUtc,
            samples);
    }

    private async Task<CandidateMeasurement> MeasureBaselineAsync(
        int physicalCoreId,
        CancellationToken cancellationToken)
    {
        var first = await MeasureCandidateAsync(physicalCoreId, 0, 0, cancellationToken);
        var second = await MeasureCandidateAsync(physicalCoreId, 0, 0, cancellationToken);
        var samples = first.Samples.Concat(second.Samples).ToArray();
        var statistics = Sampling.Calculate(
            samples,
            _algorithm.MinimumValidSamples * 2,
            _algorithm.MaximumSampleStandardDeviationV);
        return new CandidateMeasurement(
            physicalCoreId,
            0,
            statistics.TrimmedMeanV,
            0,
            statistics.TrimmedMeanV,
            statistics,
            samples[^1].WallTimeUtc,
            samples);
    }

    private async Task WriteAndVerifyAsync(
        IReadOnlyDictionary<int, int> expected,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Limits.ValidateOffsets(expected);
        Exception? lastError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await _backend.SetOffsetsAsync(expected, cancellationToken);
                await _backend.VerifyOffsetsAsync(expected, cancellationToken);
                Emit("layout_verified", ("offsets", expected));
                return;
            }
            catch (BackendException exception)
            {
                lastError = exception;
            }
        }
        throw new BackendException(
            "CO write/read-back verification failed after one retry.",
            lastError);
    }

    private async Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequireWorkload();
        if (_settleOverride is not null)
        {
            await _settleOverride(duration, cancellationToken);
            RequireWorkload();
            return;
        }
        var remaining = duration;
        while (remaining > TimeSpan.Zero)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequireWorkload();
            var slice = remaining > TimeSpan.FromMilliseconds(100)
                ? TimeSpan.FromMilliseconds(100)
                : remaining;
            await Task.Delay(slice, cancellationToken);
            remaining -= slice;
        }
    }

    private void RequireWorkload()
    {
        if (!_workload.IsRunning)
            throw new BackendException("One or more light-workload workers exited.");
    }

    private void Transition(SessionState target)
    {
        StateMachine.Transition(target);
        Emit("state_changed", ("state", StateValue(target)));
    }

    private void Emit(string name, params (string Key, object? Value)[] data) =>
        EventEmitted?.Invoke(
            this,
            new AlignmentEvent(name, data.ToDictionary(item => item.Key, item => item.Value)));

    private static IReadOnlyList<RankedCore> ValidateRanking(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<int> physicalCoreIds)
    {
        var expected = physicalCoreIds.Order().ToArray();
        var actual = ranking.Select(core => core.PhysicalCoreId).Order().ToArray();
        if (!actual.SequenceEqual(expected) ||
            !ranking.Select(core => core.Rank).SequenceEqual(
                Enumerable.Range(1, ranking.Count)) ||
            ranking.Count(core => core.IsGoldCore) != 1 ||
            !ranking[0].IsGoldCore)
            throw new ArgumentException("Core ranking is incomplete or inconsistent.");
        return ranking;
    }

    private static RankedCore SelectReferenceCore(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyDictionary<int, CandidateMeasurement> baselines,
        double tolerance)
    {
        var reference = ranking[0];
        var voltage = baselines[reference.PhysicalCoreId].RepresentativeVoltageV;
        foreach (var core in ranking.Skip(1))
        {
            var candidate = baselines[core.PhysicalCoreId].RepresentativeVoltageV;
            if (candidate < voltage - tolerance)
            {
                reference = core;
                voltage = candidate;
            }
        }
        return reference;
    }

    private static RankedCore[] RankByMeasuredVoltage(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyDictionary<int, CandidateMeasurement> baselines) =>
        ranking
            .OrderBy(core => baselines[core.PhysicalCoreId].RepresentativeVoltageV)
            .ThenBy(core => core.Rank)
            .Select((core, index) => core with
            {
                Rank = index + 1,
                QualityScore = baselines[core.PhysicalCoreId].RepresentativeVoltageV,
                IsGoldCore = index == 0,
                IsSilverCore = index == 1,
                Source = "measured-voltage",
            })
            .ToArray();

    private static CandidateMeasurement WithReference(
        CandidateMeasurement measurement,
        double referenceVoltage) => measurement with
        {
            ReferenceVoltageV = referenceVoltage,
            AbsoluteErrorV = Matching.VoltageError(
                measurement.RepresentativeVoltageV,
                referenceVoltage),
        };

    private static CoreAlignmentResult ZeroOffsetResult(
        RankedCore core,
        CandidateMeasurement measurement) => new(
            core.PhysicalCoreId,
            core.LogicalCpuIds,
            core.Rank,
            core.IsGoldCore,
            core.IsSilverCore,
            0,
            measurement.RepresentativeVoltageV,
            measurement.ReferenceVoltageV,
            measurement.RepresentativeVoltageV - measurement.ReferenceVoltageV,
            true,
            MatchStatus.Matched,
            [measurement]);

    public static string StatusValue(MatchStatus status) => status switch
    {
        MatchStatus.Matched => "matched",
        MatchStatus.NearestMatch => "nearest_match",
        MatchStatus.LimitReached => "limit_reached",
        MatchStatus.MeasurementUnstable => "measurement_unstable",
        MatchStatus.SensorFailure => "sensor_failure",
        MatchStatus.Cancelled => "cancelled",
        _ => "failed",
    };

    public static string StateValue(SessionState state) =>
        string.Concat(state.ToString().Select((character, index) =>
            index > 0 && char.IsUpper(character)
                ? "_" + char.ToLowerInvariant(character)
                : char.ToLowerInvariant(character).ToString()));
}
