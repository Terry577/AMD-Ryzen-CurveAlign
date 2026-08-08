# `src/CurveAlign.Infrastructure/Execution/RemoteCalculationHardwareExecutor.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public RemoteCalculationHardwareExecutor(
        IRemoteCalculationTransport transport,
        ICurveOptimizerBackend curveBackend,
        IFrequencyLimitBackend frequencyBackend,
        IVoltageProvider voltageProvider,
        IWorkloadController workload,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        ICombinedHardwareStateBackend? combinedHardwareStateBackend = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _curveBackend = curveBackend ?? throw new ArgumentNullException(nameof(curveBackend));
        _frequencyBackend = frequencyBackend ??
            throw new ArgumentNullException(nameof(frequencyBackend));
        _combinedHardwareStateBackend = combinedHardwareStateBackend;
        _voltageProvider = voltageProvider ??
            throw new ArgumentNullException(nameof(voltageProvider));
        _workload = workload ?? throw new ArgumentNullException(nameof(workload));
        _delay = delay ?? Task.Delay;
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
            try
            {
                if (_combinedHardwareStateBackend is not null)
                {
                    var actual = await _combinedHardwareStateBackend
                        .ApplyAndReadHardwareStateAsync(
                            offsets,
                            fmaxMhz,
                            CancellationToken.None);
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
                        CancellationToken.None);
                    await _curveBackend.VerifyOffsetsAsync(
                        offsets,
                        CancellationToken.None);
                    await _frequencyBackend.SetFmaxAsync(
                        fmaxMhz,
                        CancellationToken.None);
                    var actualFmax = await _frequencyBackend.GetFmaxAsync(
                        CancellationToken.None);
                    if (actualFmax != fmaxMhz)
                    {
                        throw new InvalidOperationException(
                            $"FMax restoration expected {fmaxMhz} but read " +
                            $"{actualFmax}.");
                    }
                }
                if (stopError is not null)
                {
                    throw new InvalidOperationException(
                        "The hardware state was restored but the light workload " +
                        "could not be confirmed stopped.",
                        stopError);
                }
                return;
            }
            catch (Exception exception)
            {
                lastError = exception;
            }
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
        await _workload.StopAsync(CancellationToken.None);
        if (_workload.IsRunning)
            throw new InvalidOperationException(
                "The light workload did not stop.");
    }

    private static void ValidateUserDecisionAction(
        RemoteAwaitUserDecisionAction action)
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
                "The server requested an unsupported user decision.");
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
```
