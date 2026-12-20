// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Calculation.Engine;
using CurveAlign.Infrastructure.Persistence;
using System.Diagnostics;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Execution;

public sealed record CalculationExecutionResult(
    Guid SessionId, DateTimeOffset StartedAt,
    CalculationResult Result,
    IReadOnlyDictionary<int, int> RestoredOffsets,
    int RestoredFmaxMhz,
    IReadOnlyList<CapturedMeasurementWindow> CapturedWindows);

public sealed record CapturedMeasurementWindow(
    MeasureVoltageWindowDecision Action,
    VoltageWindowEvidence Evidence,
    DateTimeOffset CapturedAtUtc);

public sealed class CalculationAbortedException(
    string reasonCode,
    string message) : Exception(message)
{
    public string ReasonCode { get; } = reasonCode;
}

public sealed class CalculationRecoveryException(
    Exception operationError,
    Exception recoveryError)
    : Exception(
        "The local calculation failed and the pre-run hardware state " +
        "could not be fully restored.",
        new AggregateException(operationError, recoveryError))
{
    public Exception OperationError { get; } = operationError;

    public Exception RecoveryError { get; } = recoveryError;
}

/// <summary>
/// Validates each local decision, records its evidence and verifies hardware restoration.
/// </summary>
public sealed class CalculationHardwareExecutor
{
    private const int MinimumHardwareOffset = -50;
    private const int MaximumHardwareOffset = 50;
    private const int MinimumFmaxMhz = ProductLimits.MinimumFmaxMhz;
    private const int FmaxStepMhz = ProductLimits.FmaxStepMhz;
    private const int MaximumFmaxMhz = ProductLimits.MaximumFmaxMhz;
    private const int MaximumPhysicalCores = 256;
    private const int MinimumSampleIntervalMilliseconds = 10;
    private const int MaximumSampleIntervalMilliseconds = 5_000;
    private const int MaximumSampleWindowMilliseconds = 120_000;
    private const int MaximumSettleMilliseconds = 60_000;
    private const int MaximumSampleCount =
        ProductLimits.MaximumSamplesPerVoltageWindow;

    private readonly ICurveOptimizerBackend _curveBackend;
    private readonly IFrequencyLimitBackend _frequencyBackend;
    private readonly ICombinedHardwareStateBackend? _combinedHardwareStateBackend;
    private readonly IVoltageProvider _voltageProvider;
    private readonly IWorkloadController _workload;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    public CalculationHardwareExecutor(
        ICurveOptimizerBackend curveBackend,
        IFrequencyLimitBackend frequencyBackend,
        IVoltageProvider voltageProvider,
        IWorkloadController workload,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ICombinedHardwareStateBackend? combinedHardwareStateBackend = null)
    {
        _curveBackend = curveBackend ?? throw new ArgumentNullException(nameof(curveBackend));
        _frequencyBackend = frequencyBackend ??
            throw new ArgumentNullException(nameof(frequencyBackend));
        _combinedHardwareStateBackend = combinedHardwareStateBackend;
        _voltageProvider = voltageProvider ??
            throw new ArgumentNullException(nameof(voltageProvider));
        _workload = workload ?? throw new ArgumentNullException(nameof(workload));
        _delay = delay ?? Task.Delay;
    }

    public async Task<CalculationExecutionResult> RunAsync(
        CalculationStartRequest request, string environmentId, string topologyHash, DateTimeOffset startedAt,
        Func<AwaitUserDecisionDecision, CancellationToken, Task<bool>>?
            userDecision,
        IProgress<DecisionProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_workload.IsRunning)
            throw new InvalidOperationException(
                "The light-workload controller is already running.");

        var topology = await _curveBackend.GetEnabledCoreMappingAsync(
            cancellationToken);
        Dictionary<int, int> preRunOffsets;
        int preRunFmax;
        if (_combinedHardwareStateBackend is not null)
        {
            var preRunState = await _combinedHardwareStateBackend
                .ReadHardwareStateAsync(cancellationToken);
            preRunOffsets = new Dictionary<int, int>(preRunState.Offsets);
            preRunFmax = preRunState.FmaxMhz;
        }
        else
        {
            preRunOffsets = new Dictionary<int, int>(
                await _curveBackend.GetOffsetsAsync(cancellationToken));
            preRunFmax = await _frequencyBackend.GetFmaxAsync(cancellationToken);
        }
        ValidateHardwareState(topology, preRunOffsets, preRunFmax);
        ValidateStartRequest(request, topology, preRunOffsets, preRunFmax);
        var verifiedHardwareState = new VerifiedHardwareState(
            preRunOffsets,
            preRunFmax);

        var engine = new CalculationEngine();
        var transition = engine.Start(request);
        var sid = Guid.Parse(request.SessionId);
        using var history = new LocalHistory(request, environmentId, topologyHash, startedAt);
        var captured = new List<CapturedMeasurementWindow>();
        var dirty = false;
        var loaded = false;
        var restored = false;
        var restoringOriginal = false;
        var originalVerified = false;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var decision = transition.Decision;
                progress?.Report(decision.Progress);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                if (CalculationActionDeadlinePolicy.RequiresEvidence(decision))
                {
                    var now = DateTimeOffset.UtcNow;
                    deadline.CancelAfter(CalculationActionDeadlinePolicy.GetEvidenceDeadline(decision, now) - now);
                }
                CalculationEvidence evidence;
                switch (decision)
                {
                    case MeasureVoltageWindowDecision measurement:
                        ValidateMeasurementAction(measurement, topology);
                        dirty = true;
                        var window = await ExecuteMeasurementAsync(measurement,
                            verifiedHardwareState, loaded, deadline.Token);
                        loaded = measurement.UseLightWorkload;
                        captured.Add(new CapturedMeasurementWindow(measurement, window, DateTimeOffset.UtcNow));
                        evidence = window;
                        break;
                    case AwaitUserDecisionDecision prompt:
                        ValidateUserDecisionAction(prompt);
                        if (loaded) RequireWorkload();
                        await EnsureWorkloadStoppedAsync();
                        loaded = false;
                        ArgumentNullException.ThrowIfNull(userDecision);
                        var proceed = await userDecision(prompt, deadline.Token).WaitAsync(deadline.Token);
                        evidence = new UserDecisionEvidence(prompt.Token, proceed);
                        break;
                    case CompleteDecision complete:
                        ValidateTerminalRestore(complete.RestoreOffsets, complete.RestoreFmaxMhz,
                            topology, preRunOffsets);
                        var target = complete.Result.ResultCode is null
                            ? StandardFmaxLookup.Resolve(request.Cpu.Model).FmaxMhz
                            : preRunFmax;
                        if (target != complete.RestoreFmaxMhz)
                            throw new InvalidDataException("Unexpected FMax restoration target.");
                        restoringOriginal = complete.RestoreFmaxMhz == preRunFmax;
                        await RestoreExactStateAsync(preRunOffsets, complete.RestoreFmaxMhz);
                        originalVerified = restoringOriginal;
                        restoringOriginal = false;
                        cancellationToken.ThrowIfCancellationRequested();
                        restored = true;
                        history.Complete(complete);
                        return new CalculationExecutionResult(sid, startedAt, complete.Result,
                            preRunOffsets, complete.RestoreFmaxMhz, captured.ToArray());
                    case AbortDecision abort:
                        throw new CalculationAbortedException(abort.ReasonCode, abort.ReasonCode);
                    default:
                        throw new InvalidDataException("Unknown calculation decision.");
                }
                deadline.Token.ThrowIfCancellationRequested();
                var next = engine.Advance(transition.State, evidence);
                history.Append(decision, evidence, next);
                transition = next;
            }
        }
        catch (Exception error)
        {
            if (restored)
                throw;
            // The terminal restore already tried the exact pre-run state twice.
            // Do not start a second retry loop or clear its pending marker.
            if (restoringOriginal)
                throw RecordRecoveryFailure(history, new InvalidOperationException(
                    "The calculation could not finish restoring its original state."), error);
            try
            {
                if (dirty && !originalVerified)
                    await RestoreExactStateAsync(preRunOffsets, preRunFmax);
                else if (!dirty)
                    await EnsureWorkloadStoppedAsync();
            }
            catch (Exception recovery)
            {
                throw RecordRecoveryFailure(history, error, recovery);
            }
            history.Abort(error, error is OperationCanceledException && !cancellationToken.IsCancellationRequested
                ? "deadline" : (error as CalculationAbortedException)?.ReasonCode);
            throw;
        }
    }

    private static CalculationRecoveryException RecordRecoveryFailure(
        LocalHistory history, Exception operation, Exception recovery)
    {
        try
        {
            history.RecoveryFailed(operation, recovery);
        }
        catch (Exception storage)
        {
            recovery = new AggregateException(recovery, storage);
        }
        return new CalculationRecoveryException(operation, recovery);
    }

    private async Task<VoltageWindowEvidence> ExecuteMeasurementAsync(
        MeasureVoltageWindowDecision action,
        VerifiedHardwareState verifiedHardwareState,
        bool workloadExpectedRunning,
        CancellationToken cancellationToken)
    {
        if (workloadExpectedRunning)
            RequireWorkload();
        try
        {
            if (!action.UseLightWorkload)
            {
                await EnsureWorkloadStoppedAsync();
            }
            var offsetsNeedUpdate =
                !verifiedHardwareState.HasOffsets(action.Offsets);
            int? actualFmax = null;
            if (action.FmaxMhz is int targetFmax)
            {
                var fmaxIsVerified = verifiedHardwareState.TryGetFmax(
                    targetFmax,
                    out var confirmedFmax);
                if (_combinedHardwareStateBackend is not null &&
                    (offsetsNeedUpdate || !fmaxIsVerified))
                {
                    var combinedState = await ApplyAndVerifyHardwareStateAsync(
                        offsetsNeedUpdate ? action.Offsets : null,
                        fmaxIsVerified ? null : targetFmax,
                        action.Offsets,
                        targetFmax,
                        verifiedHardwareState,
                        cancellationToken);
                    confirmedFmax = combinedState.FmaxMhz;
                }
                else
                {
                    if (offsetsNeedUpdate)
                    {
                        await WriteAndVerifyOffsetsAsync(
                            action.Offsets,
                            verifiedHardwareState,
                            cancellationToken);
                    }
                    if (!fmaxIsVerified)
                    {
                        verifiedHardwareState.InvalidateFmax();
                        await _frequencyBackend.SetFmaxAsync(
                            targetFmax,
                            cancellationToken);
                        confirmedFmax = await _frequencyBackend.GetFmaxAsync(
                            cancellationToken);
                        ValidateFmax(confirmedFmax);
                        if (confirmedFmax != targetFmax)
                        {
                            throw new InvalidOperationException(
                                "FMax write/read-back verification failed.");
                        }
                        verifiedHardwareState.ConfirmFmax(
                            targetFmax,
                            confirmedFmax);
                    }
                }
                actualFmax = confirmedFmax;
            }
            else if (offsetsNeedUpdate)
            {
                await WriteAndVerifyOffsetsAsync(
                    action.Offsets,
                    verifiedHardwareState,
                    cancellationToken);
            }
            if (action.UseLightWorkload && !workloadExpectedRunning)
            {
                await _workload.StartAsync(
                    action.LogicalProcessorId,
                    cancellationToken);
                RequireWorkload();
            }
            await DelayWithWorkloadCheckAsync(
                TimeSpan.FromMilliseconds(action.SettleMilliseconds),
                action.UseLightWorkload,
                cancellationToken);
            await _voltageProvider.PrepareMeasurementWindowAsync(
                cancellationToken);

            var samples = new List<RawVoltageSample>(action.SampleCount);
            var cadenceStart = Stopwatch.GetTimestamp();
            long? previousTimestamp = null;
            for (var index = 0; index < action.SampleCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (action.UseLightWorkload)
                    RequireWorkload();
                if (index > 0)
                {
                    var targetElapsed = TimeSpan.FromMilliseconds(
                        checked((long)index * action.SampleIntervalMilliseconds));
                    var elapsed = Stopwatch.GetElapsedTime(cadenceStart);
                    if (elapsed < targetElapsed)
                    {
                        await DelayWithWorkloadCheckAsync(
                            targetElapsed - elapsed,
                            action.UseLightWorkload,
                            cancellationToken);
                    }
                }

                var sample = await _voltageProvider.ReadVoltageAsync(
                    cancellationToken);
                if (!double.IsFinite(sample.VoltageV))
                    throw new InvalidDataException(
                        "The voltage source returned a non-finite value.");
                var microvolts64 = checked((long)Math.Round(
                    sample.VoltageV * 1_000_000d,
                    MidpointRounding.AwayFromZero));
                if (microvolts64 is <= 0 or > 2_000_000)
                    throw new InvalidDataException(
                        "The voltage source returned an out-of-range value.");
                if (sample.MonotonicNanoseconds < 0 ||
                    (previousTimestamp is not null &&
                     sample.MonotonicNanoseconds <= previousTimestamp.Value))
                {
                    throw new InvalidDataException(
                        "The voltage source returned non-monotonic timestamps.");
                }
                previousTimestamp = sample.MonotonicNanoseconds;
                samples.Add(new RawVoltageSample(
                    sample.MonotonicNanoseconds,
                    checked((int)microvolts64)));
            }

            Dictionary<int, int> actualOffsets;
            if (_combinedHardwareStateBackend is not null &&
                action.FmaxMhz is int expectedEndingFmax)
            {
                verifiedHardwareState.InvalidateAll();
                var endingState = await _combinedHardwareStateBackend
                    .ReadHardwareStateAsync(cancellationToken);
                actualOffsets = new Dictionary<int, int>(endingState.Offsets);
                EnsureOffsetsEqual(actualOffsets, action.Offsets, "measurement");
                ValidateFmax(endingState.FmaxMhz);
                if (endingState.FmaxMhz != expectedEndingFmax ||
                    endingState.FmaxMhz != actualFmax)
                {
                    throw new InvalidOperationException(
                        "FMax changed during the voltage measurement window.");
                }
                verifiedHardwareState.ConfirmOffsets(actualOffsets);
                verifiedHardwareState.ConfirmFmax(
                    expectedEndingFmax,
                    endingState.FmaxMhz);
            }
            else
            {
                verifiedHardwareState.InvalidateOffsets();
                actualOffsets = new Dictionary<int, int>(
                    await _curveBackend.GetOffsetsAsync(cancellationToken));
                EnsureOffsetsEqual(actualOffsets, action.Offsets, "measurement");
                verifiedHardwareState.ConfirmOffsets(actualOffsets);
            }
            if (_combinedHardwareStateBackend is null &&
                action.FmaxMhz is int expectedFmax)
            {
                verifiedHardwareState.InvalidateFmax();
                var endingFmax = await _frequencyBackend.GetFmaxAsync(
                    cancellationToken);
                ValidateFmax(endingFmax);
                if (endingFmax != expectedFmax || endingFmax != actualFmax)
                {
                    throw new InvalidOperationException(
                        "FMax changed during the voltage measurement window.");
                }
                verifiedHardwareState.ConfirmFmax(
                    expectedFmax,
                    endingFmax);
            }
            if (action.UseLightWorkload)
                RequireWorkload();
            return new VoltageWindowEvidence(
                action.Token,
                actualOffsets,
                actualFmax,
                action.PhysicalCoreId,
                action.LogicalProcessorId,
                samples);
        }
        catch (Exception operationError)
        {
            try
            {
                await EnsureWorkloadStoppedAsync();
            }
            catch (Exception stopError)
            {
                throw new AggregateException(operationError, stopError);
            }
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(operationError).Throw();
            throw;
        }
    }

    private async Task WriteAndVerifyOffsetsAsync(
        IReadOnlyDictionary<int, int> offsets,
        VerifiedHardwareState verifiedHardwareState,
        CancellationToken cancellationToken)
    {
        verifiedHardwareState.InvalidateOffsets();
        Exception? lastError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await _curveBackend.SetOffsetsAsync(offsets, cancellationToken);
                await _curveBackend.VerifyOffsetsAsync(offsets, cancellationToken);
                verifiedHardwareState.ConfirmOffsets(offsets);
                return;
            }
            catch (Exception exception) when (
                exception is not OperationCanceledException ||
                !cancellationToken.IsCancellationRequested)
            {
                verifiedHardwareState.InvalidateOffsets();
                lastError = exception;
            }
        }
        throw new InvalidOperationException(
            "CO write/read-back verification failed after one retry.",
            lastError);
    }

    private async Task<HardwareControlState> ApplyAndVerifyHardwareStateAsync(
        IReadOnlyDictionary<int, int>? offsetsToApply,
        int? fmaxToApply,
        IReadOnlyDictionary<int, int> expectedOffsets,
        int expectedFmax,
        VerifiedHardwareState verifiedHardwareState,
        CancellationToken cancellationToken)
    {
        var backend = _combinedHardwareStateBackend ??
            throw new InvalidOperationException(
                "A combined hardware state backend is not available.");
        verifiedHardwareState.InvalidateAll();
        Exception? lastError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var state = await backend.ApplyAndReadHardwareStateAsync(
                    attempt == 0 ? offsetsToApply : expectedOffsets,
                    attempt == 0 ? fmaxToApply : expectedFmax,
                    cancellationToken);
                EnsureOffsetsEqual(
                    state.Offsets,
                    expectedOffsets,
                    "combined hardware write");
                ValidateFmax(state.FmaxMhz);
                if (state.FmaxMhz != expectedFmax)
                {
                    throw new InvalidOperationException(
                        "Combined FMax write/read-back verification failed.");
                }
                verifiedHardwareState.ConfirmOffsets(state.Offsets);
                verifiedHardwareState.ConfirmFmax(
                    expectedFmax,
                    state.FmaxMhz);
                return new HardwareControlState(
                    new Dictionary<int, int>(state.Offsets),
                    state.FmaxMhz);
            }
            catch (Exception exception) when (
                exception is not OperationCanceledException ||
                !cancellationToken.IsCancellationRequested)
            {
                verifiedHardwareState.InvalidateAll();
                lastError = exception;
            }
        }
        throw new InvalidOperationException(
            "Combined CO/FMax write/read-back verification failed after one retry.",
            lastError);
    }

    private async Task RestoreExactStateAsync(
        IReadOnlyDictionary<int, int> offsets,
        int fmaxMhz)
    {
        Exception? stopError = null;
        try
        {
            await EnsureWorkloadStoppedAsync();
        }
        catch (Exception exception)
        {
            // Still restore the bounded CO/FMax state. A workload-stop failure
            // must be reported, but it must not prevent the independent SMU
            // recovery attempt.
            stopError = exception;
        }
        Exception? lastError = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var recovery = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                if (_combinedHardwareStateBackend is not null)
                {
                    var applied = await _combinedHardwareStateBackend
                        .ApplyAndReadHardwareStateAsync(
                            offsets,
                            fmaxMhz,
                            recovery.Token);
                    EnsureOffsetsEqual(applied.Offsets, offsets, "combined restoration");
                    if (applied.FmaxMhz != fmaxMhz)
                        throw new InvalidOperationException("Combined FMax restoration readback failed.");
                    // Require a new Arca invocation after the write process has exited.
                    var actual = await _combinedHardwareStateBackend.ReadHardwareStateAsync(recovery.Token);
                    EnsureOffsetsEqual(actual.Offsets, offsets, "restoration");
                    ValidateFmax(actual.FmaxMhz);
                    if (actual.FmaxMhz != fmaxMhz)
                    {
                        throw new InvalidOperationException(
                            $"FMax restoration expected {fmaxMhz} but read " +
                            $"{actual.FmaxMhz}.");
                    }
                }
                else
                {
                    await _curveBackend.SetOffsetsAsync(
                        offsets,
                        recovery.Token);
                    await _curveBackend.VerifyOffsetsAsync(
                        offsets,
                        recovery.Token);
                    await _frequencyBackend.SetFmaxAsync(
                        fmaxMhz,
                        recovery.Token);
                    var actualFmax = await _frequencyBackend.GetFmaxAsync(
                        recovery.Token);
                    if (actualFmax != fmaxMhz)
                    {
                        throw new InvalidOperationException(
                            $"FMax restoration expected {fmaxMhz} but read " +
                            $"{actualFmax}.");
                    }
                    await _curveBackend.VerifyOffsetsAsync(offsets, recovery.Token);
                }
            }
            catch (Exception exception)
            {
                lastError = exception;
                continue;
            }

            // A stop failure still blocks completion. Rewriting a verified CPU state
            // cannot fix the workload and would duplicate the recovery write.
            if (stopError is not null)
                throw new InvalidOperationException(
                    "The hardware state was restored but the light workload " +
                    "could not be confirmed stopped.",
                    stopError);
            return;
        }
        if (stopError is not null && lastError is not null)
            lastError = new AggregateException(stopError, lastError);
        throw new InvalidOperationException(
            "The exact hardware state could not be restored after one retry.",
            lastError);
    }

    private async Task DelayWithWorkloadCheckAsync(
        TimeSpan duration,
        bool requireWorkload,
        CancellationToken cancellationToken)
    {
        var remaining = duration;
        while (remaining > TimeSpan.Zero)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (requireWorkload)
                RequireWorkload();
            var slice = remaining > TimeSpan.FromMilliseconds(100)
                ? TimeSpan.FromMilliseconds(100)
                : remaining;
            await _delay(slice, cancellationToken);
            remaining -= slice;
        }
        if (requireWorkload)
            RequireWorkload();
    }

    private void RequireWorkload()
    {
        if (!_workload.IsRunning)
            throw new InvalidOperationException(
                "The allow-listed light workload stopped unexpectedly.");
    }

    private async Task EnsureWorkloadStoppedAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await _workload.StopAsync(stop.Token);
        if (_workload.IsRunning)
            throw new InvalidOperationException(
                "The light workload did not stop.");
    }

    private static void ValidateStartRequest(
        CalculationStartRequest request,
        CoreTopology topology,
        IReadOnlyDictionary<int, int> actualOffsets,
        int actualFmax)
    {
        if (request.Cpu is null || request.InitialHardware is null ||
            request.Settings is null ||
            request.Cpu.PhysicalCoreCount is < 1 or > MaximumPhysicalCores ||
            request.Cpu.Cores.Count != request.Cpu.PhysicalCoreCount ||
            request.Cpu.LogicalProcessorCount < request.Cpu.PhysicalCoreCount)
        {
            throw new ArgumentException(
                "The calculation request does not match the live hardware.",
                nameof(request));
        }
        ValidateOffsets(request.InitialHardware.Offsets, topology);
        ValidateFmax(request.InitialHardware.FmaxMhz);
        var initialHardwareMatches =
            request.InitialHardware.FmaxMhz == actualFmax &&
            OffsetsEqual(request.InitialHardware.Offsets, actualOffsets);
        if (!initialHardwareMatches)
        {
            throw new ArgumentException(
                "The calculation request does not match the live hardware.",
                nameof(request));
        }
        var requestCores = request.Cpu.Cores.ToDictionary(
            core => core.PhysicalCoreId);
        if (!requestCores.Keys.Order().SequenceEqual(topology.PhysicalCoreIds) ||
            request.Cpu.LogicalProcessorCount !=
            topology.PhysicalToLogical.Values.Sum(ids => ids.Count))
        {
            throw new ArgumentException(
                "The calculation CPU topology does not match the backend.",
                nameof(request));
        }
        foreach (var physicalCoreId in topology.PhysicalCoreIds)
        {
            var expectedLogical = topology.LogicalIdsFor(physicalCoreId)
                .Order()
                .ToArray();
            if (!requestCores[physicalCoreId].LogicalProcessorIds
                    .Order()
                    .SequenceEqual(expectedLogical))
            {
                throw new ArgumentException(
                    "The calculation logical processor mapping is stale.",
                    nameof(request));
            }
        }
        var logical = requestCores.Values.SelectMany(core => core.LogicalProcessorIds);
        if (logical.Distinct().Count() != request.Cpu.LogicalProcessorCount)
            throw new ArgumentException("Logical processor mapping is incomplete.", nameof(request));
    }

    private static void ValidateMeasurementAction(
        MeasureVoltageWindowDecision action,
        CoreTopology topology)
    {
        ArgumentNullException.ThrowIfNull(action.Offsets);
        ValidateOffsets(action.Offsets, topology);
        if (action.Offsets.Values.Any(value =>
                value > ProductLimits.MaximumApplicableCoOffset))
        {
            throw new InvalidDataException(
                "A measurement action cannot apply a positive CO offset.");
        }
        if (!topology.PhysicalToLogical.TryGetValue(
                action.PhysicalCoreId,
                out var logicalIds) ||
            !logicalIds.Contains(action.LogicalProcessorId) ||
            action.SettleMilliseconds is < 0 or > MaximumSettleMilliseconds ||
            action.SampleIntervalMilliseconds is
                < MinimumSampleIntervalMilliseconds or
                > MaximumSampleIntervalMilliseconds ||
            action.SampleCount is < 2 or > MaximumSampleCount)
        {
            throw new InvalidDataException(
                "The measurement action exceeds the hardware executor limits.");
        }
        var windowMilliseconds = checked(
            (long)(action.SampleCount - 1) *
            action.SampleIntervalMilliseconds);
        if (windowMilliseconds > MaximumSampleWindowMilliseconds)
            throw new InvalidDataException(
                "The measurement action requests an excessive sample window.");
        if (action.FmaxMhz is int fmax)
            ValidateFmax(fmax);
    }

    private static void ValidateUserDecisionAction(
        AwaitUserDecisionDecision action)
    {
        if (!string.Equals(
                action.PromptCode,
                "continue_voltage_limit_round",
                StringComparison.Ordinal) ||
            action.CompletedTargetMicrovolts is <= 0 or > 2_000_000 ||
            action.NextTargetMicrovolts is <= 0 or > 2_000_000 ||
            action.NextTargetMicrovolts >= action.CompletedTargetMicrovolts)
        {
            throw new InvalidDataException(
                "The engine requested an unsupported user decision.");
        }
    }

    private static void ValidateTerminalRestore(
        IReadOnlyDictionary<int, int> offsets,
        int fmaxMhz,
        CoreTopology topology,
        IReadOnlyDictionary<int, int> preRunOffsets)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        ValidateOffsets(offsets, topology);
        EnsureOffsetsEqual(offsets, preRunOffsets, "terminal restoration");
        ValidateFmax(fmaxMhz);
    }

    private static void ValidateHardwareState(
        CoreTopology topology,
        IReadOnlyDictionary<int, int> offsets,
        int fmaxMhz)
    {
        ValidateOffsets(offsets, topology);
        ValidateFmax(fmaxMhz);
    }

    private static void ValidateOffsets(
        IReadOnlyDictionary<int, int> offsets,
        CoreTopology topology)
    {
        if (!offsets.Keys.Order().SequenceEqual(topology.PhysicalCoreIds) ||
            offsets.Values.Any(value =>
                value is < MinimumHardwareOffset or > MaximumHardwareOffset))
        {
            throw new InvalidDataException(
                "The complete CO layout is outside the hardware transport limits.");
        }
    }

    private static void ValidateFmax(int fmaxMhz)
    {
        if (fmaxMhz is < MinimumFmaxMhz or > MaximumFmaxMhz ||
            fmaxMhz % FmaxStepMhz != 0)
        {
            throw new InvalidDataException(
                "FMax is outside the hardware transport limits.");
        }
    }

    private static void EnsureOffsetsEqual(
        IReadOnlyDictionary<int, int> actual,
        IReadOnlyDictionary<int, int> expected,
        string operation)
    {
        if (!OffsetsEqual(actual, expected))
        {
            throw new InvalidOperationException(
                $"The {operation} CO read-back does not match the expected layout.");
        }
    }

    private static bool OffsetsEqual(
        IReadOnlyDictionary<int, int> actual,
        IReadOnlyDictionary<int, int> expected) =>
        actual.Count == expected.Count &&
        actual.All(pair =>
            expected.TryGetValue(pair.Key, out var value) &&
            value == pair.Value);


    /// <summary>
    /// Tracks only hardware state that has been confirmed by a live read-back.
    /// A cache hit suppresses an identical write, never the evidence-window
    /// read-back which remains the drift-detection boundary.
    /// </summary>
    private sealed class VerifiedHardwareState
    {
        private Dictionary<int, int>? _offsets;
        private int? _fmaxTargetMhz;
        private int? _actualFmaxMhz;

        public VerifiedHardwareState(
            IReadOnlyDictionary<int, int> offsets,
            int fmaxMhz)
        {
            ConfirmOffsets(offsets);
            ConfirmFmax(fmaxMhz, fmaxMhz);
        }

        public bool HasOffsets(IReadOnlyDictionary<int, int> expected) =>
            _offsets is not null &&
            _offsets.Count == expected.Count &&
            _offsets.All(pair =>
                expected.TryGetValue(pair.Key, out var value) &&
                value == pair.Value);

        public bool TryGetFmax(int targetFmaxMhz, out int actualFmaxMhz)
        {
            if (_fmaxTargetMhz == targetFmaxMhz &&
                _actualFmaxMhz is int confirmed)
            {
                actualFmaxMhz = confirmed;
                return true;
            }
            actualFmaxMhz = default;
            return false;
        }

        public void ConfirmOffsets(IReadOnlyDictionary<int, int> offsets) =>
            _offsets = new Dictionary<int, int>(offsets);

        public void ConfirmFmax(int targetFmaxMhz, int actualFmaxMhz)
        {
            _fmaxTargetMhz = targetFmaxMhz;
            _actualFmaxMhz = actualFmaxMhz;
        }

        public void InvalidateOffsets() => _offsets = null;

        public void InvalidateFmax()
        {
            _fmaxTargetMhz = null;
            _actualFmaxMhz = null;
        }

        public void InvalidateAll()
        {
            InvalidateOffsets();
            InvalidateFmax();
        }
    }
}
