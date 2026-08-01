using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Algorithm;

public sealed record AlignmentEvent(
    string Name,
    IReadOnlyDictionary<string, object?> Data);

public sealed partial class AlignmentEngine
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
    private readonly CoreCcdTopology? _ccdTopology;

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
        Func<TimeSpan, CancellationToken, Task>? settleOverride = null,
        CoreCcdTopology? ccdTopology = null)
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
        _ccdTopology = ccdTopology;
        _algorithm.Validate();
        _sampling.Validate();
        if (_targetFmaxMhz is not null && _fmaxBackend is null)
            throw new ArgumentException("An FMax backend is required for a target FMax.");
    }

    public SessionStateMachine StateMachine { get; } = new();
    public event EventHandler<AlignmentEvent>? EventEmitted;

    public async Task<AlignmentSessionResult> RunAsync(
        string sensorId,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        var sessionId = Guid.NewGuid().ToString();
        var results = new List<CoreAlignmentResult>();
        var ranking = new List<RankedCore>();
        var ccdResults = new List<CcdAlignmentResult>();
        var zeroOffsetBaselines = new List<ZeroOffsetBaselineResult>();
        var rankingBaselines = new List<ZeroOffsetBaselineResult>();
        var sessionCcdCount = 1;
        var profiles = new List<VoltageProfileResult>();
        var alignedStartingProfiles = new List<VoltageProfileResult>();
        RankedCore? referenceCore = null;
        var referenceVoltage = double.NaN;
        var providerInitialized = false;
        var cancelled = false;
        IReadOnlyDictionary<int, int>? initialOffsets = null;
        IReadOnlyDictionary<int, int> restoredOffsets =
            new Dictionary<int, int>();
        // Kept under the legacy result name for report compatibility. The
        // value now means that the exact pre-run per-core CO state was kept or
        // restored successfully, rather than that every core ended at zero.
        var restoredToZero = false;
        var restoredFmax = _targetFmaxMhz is null;
        int? originalFmax = null;
        int? testFmax = null;
        int? restoreTargetFmax = null;
        int? restoredFmaxMhz = null;
        var fmaxRestoreSource = StandardFmaxPolicy.NotApplicableSource;
        Exception? primaryError = null;
        Exception? restoreError = null;
        Exception? fmaxRestoreError = null;
        Exception? cleanupError = null;

        Transition(SessionState.Preflight);
        try
        {
            var topology = await _backend.GetEnabledCoreMappingAsync(cancellationToken);
            var ccdTopology = _ccdTopology ?? CoreCcdTopology.ForSingleCcd(topology);
            sessionCcdCount = ccdTopology.CcdCount;
            if (!ccdTopology.PhysicalCoreToCcd.Keys.Order()
                    .SequenceEqual(topology.PhysicalCoreIds))
                throw new BackendException("CCD topology does not match the enabled core topology.");
            Transition(SessionState.SavingInitialState);
            var observedOffsets = await _backend.GetOffsetsAsync(cancellationToken);
            Limits.ValidateHardwareOffsets(observedOffsets);
            if (!observedOffsets.Keys.Order().SequenceEqual(topology.PhysicalCoreIds))
                throw new BackendException("Backend did not return every physical core offset.");
            initialOffsets = new Dictionary<int, int>(observedOffsets);

            if (_targetFmaxMhz is not null)
            {
                originalFmax = Limits.ValidateFmax(
                    await _fmaxBackend!.GetFmaxAsync(cancellationToken));
                var restoreDecision = StandardFmaxPolicy.ResolveRestoreTarget(
                    _cpuInfo.Model,
                    originalFmax.Value);
                restoreTargetFmax = restoreDecision.RestoreTargetFmaxMhz;
                fmaxRestoreSource = restoreDecision.Source;
                var requestedFmax = _targetFmaxMhz.Value;
                testFmax = originalFmax;
                Emit("fmax_saved",
                    ("original_fmax_mhz", originalFmax),
                    ("pre_run_fmax_mhz", originalFmax),
                    ("requested_fmax_mhz", requestedFmax),
                    ("target_fmax_mhz", requestedFmax),
                    ("restore_target_fmax_mhz", restoreTargetFmax),
                    ("fmax_restore_source", fmaxRestoreSource),
                    ("standard_fmax_mhz", restoreDecision.StandardFmaxMhz));
                if (requestedFmax != originalFmax)
                {
                    await _fmaxBackend.SetFmaxAsync(requestedFmax, cancellationToken);
                    testFmax = Limits.ValidateFmax(
                        await _fmaxBackend.GetFmaxAsync(cancellationToken));
                }
                Emit("fmax_applied",
                    ("original_fmax_mhz", originalFmax),
                    ("pre_run_fmax_mhz", originalFmax),
                    ("requested_fmax_mhz", requestedFmax),
                    ("target_fmax_mhz", testFmax),
                    ("actual_fmax_mhz", testFmax),
                    ("firmware_clamped", testFmax != requestedFmax),
                    ("restore_target_fmax_mhz", restoreTargetFmax),
                    ("fmax_restore_source", fmaxRestoreSource));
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
                topology.PhysicalCoreIds,
                ccdTopology).ToList();
            Transition(SessionState.RankingCores);
            Transition(SessionState.StartingWorkload);
            await _workload.StartAsync(ranking[0].LogicalCpuIds[0], cancellationToken);
            Emit("workload_started");

            zeroOffsetBaselines.AddRange(await MeasureZeroOffsetBaselinesAsync(
                ranking,
                topology.PhysicalCoreIds,
                ccdTopology.CcdCount,
                cancellationToken));
            profiles.AddRange(CreateZeroOffsetProfiles(ranking, zeroOffsetBaselines));

            Transition(SessionState.MeasuringReference);

            var baselines = new Dictionary<int, CandidateMeasurement>();
            for (var index = 0; index < ranking.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var core = ranking[index];
                await _workload.StartAsync(core.LogicalCpuIds[0], cancellationToken);
                Emit("core_started",
                    ("core_id", core.PhysicalCoreId),
                    ("ccd_id", core.CcdId),
                    ("rank", core.Rank),
                    ("total_cores", ranking.Count));
                Emit("candidate_started",
                    ("core_id", core.PhysicalCoreId),
                    ("ccd_id", core.CcdId),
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
                rankingBaselines.Add(new ZeroOffsetBaselineResult(
                    core.CcdId,
                    core.PhysicalCoreId,
                    measurement,
                    measurement.CapturedAtUtc));
                Emit("baseline_completed",
                    ("core_id", core.PhysicalCoreId),
                    ("ccd_id", core.CcdId),
                    ("voltage_v", measurement.RepresentativeVoltageV),
                    ("scanned_cores", index + 1),
                    ("total_cores", ranking.Count));
            }

            var inputRanks = ranking.ToDictionary(core => core.PhysicalCoreId, core => core.Rank);
            if (_algorithm.UseMeasuredRanking)
            {
                var measuredRanking = new List<RankedCore>(ranking.Count);
                foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
                {
                    var ccdRanking = RankByMeasuredVoltage(
                        ranking.Where(core => core.CcdId == ccdId).ToArray(),
                        baselines,
                        ccdId).ToArray();
                    measuredRanking.AddRange(ccdRanking);
                    Emit("ranking_updated",
                        ("ccd_id", ccdId),
                        ("ranking", ccdRanking
                            .Select(core => core.PhysicalCoreId)
                            .ToArray()),
                        ("baseline_voltages", ccdRanking.ToDictionary(
                            core => core.PhysicalCoreId,
                            core => baselines[core.PhysicalCoreId].RepresentativeVoltageV)),
                        ("source", "measured_voltage"));
                }
                ranking = measuredRanking;
            }

            Transition(SessionState.SavingResult);
            var completedCoreCount = 0;
            foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
            {
                var ccdRanking = ranking
                    .Where(core => core.CcdId == ccdId)
                    .OrderBy(core => core.Rank)
                    .ToArray();
                var ccdReferenceCore = SelectReferenceCore(
                    ccdRanking,
                    baselines,
                    _algorithm.VoltageToleranceV);
                var referenceMeasurement = WithReference(
                    baselines[ccdReferenceCore.PhysicalCoreId],
                    baselines[ccdReferenceCore.PhysicalCoreId].RepresentativeVoltageV);
                var ccdReferenceVoltage = referenceMeasurement.RepresentativeVoltageV;
                referenceCore ??= ccdReferenceCore;
                if (ccdId == 0)
                    referenceVoltage = ccdReferenceVoltage;
                Emit("reference_selected",
                    ("ccd_id", ccdId),
                    ("core_id", ccdReferenceCore.PhysicalCoreId),
                    ("voltage_v", ccdReferenceVoltage),
                    ("original_rank", inputRanks[ccdReferenceCore.PhysicalCoreId]),
                    ("measurement_windows", 2),
                    ("sample_count", referenceMeasurement.Statistics.SampleCount),
                    ("estimator", "25_percent_trimmed_mean"));
                ccdResults.Add(new CcdAlignmentResult(
                    ccdId,
                    ccdReferenceCore.PhysicalCoreId,
                    ccdReferenceVoltage,
                    ccdRanking.Select(core => core.PhysicalCoreId).ToArray()));

                var inheritedStart = 0;
                foreach (var core in ccdRanking)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Emit("core_started",
                        ("core_id", core.PhysicalCoreId),
                        ("ccd_id", core.CcdId),
                        ("rank", core.Rank),
                        ("total_cores", ranking.Count));
                    CoreAlignmentResult result;
                    if (core.PhysicalCoreId == ccdReferenceCore.PhysicalCoreId)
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
                            ccdReferenceVoltage,
                            _algorithm.UseMeasuredRanking ? inheritedStart : 0,
                            cancellationToken);
                        Transition(SessionState.SavingResult);
                    }

                    if (_algorithm.UseMeasuredRanking)
                        inheritedStart = result.CalculatedOffset;
                    result = result with { CcdId = ccdId };
                    results.Add(result);
                    completedCoreCount++;
                    Emit("core_completed",
                        ("core_id", core.PhysicalCoreId),
                        ("ccd_id", core.CcdId),
                        ("result_offset", result.CalculatedOffset),
                        ("status", StatusValue(result.Status)),
                        ("measured_voltage_v", result.MeasuredVoltageV),
                        ("reference_voltage_v", result.ReferenceVoltageV),
                        ("voltage_delta_v", result.VoltageDeltaV),
                        ("completed_cores", completedCoreCount),
                        ("total_cores", ranking.Count));
                }
            }

            if (_algorithm.EnableVoltageLimitTest)
                profiles.AddRange(await RunVoltageLimitTestAsync(
                    ranking,
                    results,
                    topology.PhysicalCoreIds,
                    ccdResults,
                    alignedStartingProfiles,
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
                if (initialOffsets is null)
                {
                    // No CO write is possible before the snapshot completes,
                    // so the original state is already intact.
                    restoredToZero = true;
                }
                else
                {
                    var restore = await HardwareRecovery.RestoreOffsetsAsync(
                        _backend,
                        initialOffsets);
                    restoredToZero = restore.Success;
                    restoredOffsets = restore.Offsets;
                    if (!restore.Success)
                    {
                        restoreError = new BackendException(
                            restore.Error ?? "Unknown CO restoration failure.");
                    }
                }
            }
            catch (Exception exception)
            {
                restoreError = exception;
            }

            if (originalFmax is not null &&
                restoreTargetFmax is not null &&
                _fmaxBackend is not null)
            {
                Emit("fmax_restore_started",
                    ("original_fmax_mhz", originalFmax),
                    ("pre_run_fmax_mhz", originalFmax),
                    ("test_fmax_mhz", testFmax),
                    ("target_fmax_mhz", restoreTargetFmax),
                    ("restore_target_fmax_mhz", restoreTargetFmax),
                    ("fmax_restore_source", fmaxRestoreSource));
                try
                {
                    // Always enter the retrying write/read-back recovery path.
                    // A separate best-effort read here would create a gap where
                    // one transient read failure prevents any restore write.
                    var result = await HardwareRecovery.RestoreFmaxAsync(
                        _fmaxBackend,
                        restoreTargetFmax.Value);
                    restoredFmax = result.Success;
                    restoredFmaxMhz = result.Megahertz;
                    if (!restoredFmax)
                        fmaxRestoreError = new BackendException(
                            result.Error ?? "Unknown FMax restoration failure.");
                }
                catch (Exception exception)
                {
                    fmaxRestoreError = exception;
                }
                Emit("fmax_restore_completed",
                    ("success", restoredFmax),
                    ("original_fmax_mhz", originalFmax),
                    ("pre_run_fmax_mhz", originalFmax),
                    ("target_fmax_mhz", restoreTargetFmax),
                    ("restore_target_fmax_mhz", restoreTargetFmax),
                    ("restored_actual_fmax_mhz", restoredFmaxMhz),
                    ("fmax_restore_source", fmaxRestoreSource));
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
            Emit("restore_completed",
                ("success", restoredToZero),
                ("offsets", restoredOffsets));
        }

        if (restoreError is not null || fmaxRestoreError is not null)
        {
            Transition(SessionState.Failed);
            var failures = new List<string>();
            if (restoreError is not null)
                failures.Add("saved per-core CO offsets");
            if (fmaxRestoreError is not null)
                failures.Add($"FMax restore target={restoreTargetFmax} MHz");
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
            restoredFmax
            , profiles
            )
        {
            InitialOffsets = initialOffsets is null
                ? new Dictionary<int, int>()
                : new Dictionary<int, int>(initialOffsets),
            RestoredOffsets = new Dictionary<int, int>(restoredOffsets),
            RestoreTargetFmaxMhz = restoreTargetFmax,
            RestoredFmaxMhz = restoredFmaxMhz,
            FmaxRestoreSource = fmaxRestoreSource,
            CcdCount = sessionCcdCount,
            CcdResults = ccdResults,
            ZeroOffsetBaselines = zeroOffsetBaselines,
            RankingBaselines = rankingBaselines,
            AlignedStartingProfiles = alignedStartingProfiles,
        };
    }

    private async Task<IReadOnlyList<ZeroOffsetBaselineResult>> MeasureZeroOffsetBaselinesAsync(
        IReadOnlyList<RankedCore> ranking,
        IReadOnlyList<int> physicalCoreIds,
        int ccdCount,
        CancellationToken cancellationToken)
    {
        var zeroOffsets = physicalCoreIds.ToDictionary(id => id, _ => 0);
        Emit("zero_offset_baseline_started", ("offsets", zeroOffsets));
        await WriteAndVerifyAsync(zeroOffsets, cancellationToken);

        var baselines = new List<ZeroOffsetBaselineResult>(ccdCount);
        foreach (var ccdId in Enumerable.Range(0, ccdCount))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var measurementCore = ranking
                .Where(core => core.CcdId == ccdId)
                .OrderBy(core => core.Rank)
                .First();
            Emit("default_profile_started",
                ("ccd_id", ccdId),
                ("offsets", zeroOffsets));
            await _workload.StartAsync(
                measurementCore.LogicalCpuIds[0],
                cancellationToken);
            Emit("zero_offset_baseline_ccd_started",
                ("ccd_id", ccdId),
                ("core_id", measurementCore.PhysicalCoreId));
            await WaitAsync(_algorithm.SettleTime, cancellationToken);
            var measurement = await MeasureBaselineAsync(
                measurementCore.PhysicalCoreId,
                cancellationToken);
            var baseline = new ZeroOffsetBaselineResult(
                ccdId,
                measurementCore.PhysicalCoreId,
                measurement,
                DateTimeOffset.UtcNow);
            baselines.Add(baseline);
            Emit("zero_offset_baseline_ccd_completed",
                ("ccd_id", ccdId),
                ("core_id", measurementCore.PhysicalCoreId),
                ("voltage_v", measurement.RepresentativeVoltageV));
        }

        Emit("zero_offset_baseline_completed", ("ccd_count", ccdCount));
        return baselines;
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
        => await MeasureStableVoltageAsync(
            physicalCoreId,
            0,
            0,
            cancellationToken);

    private async Task<CandidateMeasurement> MeasureStableVoltageAsync(
        int physicalCoreId,
        int offset,
        double referenceVoltage,
        CancellationToken cancellationToken)
    {
        var first = await MeasureCandidateAsync(
            physicalCoreId,
            offset,
            referenceVoltage,
            cancellationToken);
        var second = await MeasureCandidateAsync(
            physicalCoreId,
            offset,
            referenceVoltage,
            cancellationToken);
        var samples = first.Samples.Concat(second.Samples).ToArray();
        var statistics = Sampling.Calculate(
            samples,
            _algorithm.MinimumValidSamples * 2,
            _algorithm.MaximumSampleStandardDeviationV);
        return new CandidateMeasurement(
            physicalCoreId,
            offset,
            statistics.TrimmedMeanV,
            referenceVoltage,
            Matching.VoltageError(statistics.TrimmedMeanV, referenceVoltage),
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
        IReadOnlyList<int> physicalCoreIds,
        CoreCcdTopology ccdTopology)
    {
        var expected = physicalCoreIds.Order().ToArray();
        var actual = ranking.Select(core => core.PhysicalCoreId).Order().ToArray();
        if (!actual.SequenceEqual(expected) ||
            ranking.Any(core =>
                core.CcdId != ccdTopology.CcdFor(core.PhysicalCoreId)))
            throw new ArgumentException("Core ranking is incomplete or inconsistent.");
        foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
        {
            var ccdRanking = ranking.Where(core => core.CcdId == ccdId).ToArray();
            if (ccdRanking.Length == 0 ||
                ccdRanking.Any(core =>
                    ccdTopology.CcdFor(core.PhysicalCoreId) != ccdId) ||
                !ccdRanking.Select(core => core.Rank)
                    .SequenceEqual(Enumerable.Range(1, ccdRanking.Length)) ||
                (ccdId == 0 &&
                 (ccdRanking.Count(core => core.IsGoldCore) != 1 ||
                  !ccdRanking[0].IsGoldCore)) ||
                (ccdId != 0 &&
                 ccdRanking.Any(core => core.IsGoldCore || core.IsSilverCore)))
                throw new ArgumentException("Per-CCD core ranking is incomplete or inconsistent.");
        }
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
        IReadOnlyDictionary<int, CandidateMeasurement> baselines,
        int ccdId) =>
        ranking
            .OrderBy(core => baselines[core.PhysicalCoreId].RepresentativeVoltageV)
            .ThenBy(core => core.Rank)
            .Select((core, index) => core with
            {
                Rank = index + 1,
                QualityScore = baselines[core.PhysicalCoreId].RepresentativeVoltageV,
                IsGoldCore = ccdId == 0 && index == 0,
                IsSilverCore = ccdId == 0 && index == 1,
                Source = "measured-voltage",
                CcdId = ccdId,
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
            [measurement])
        {
            CcdId = core.CcdId,
        };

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
