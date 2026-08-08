# `tests/CurveAlign.Tests/RemoteCalculationProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void InvalidSignedFmaxResultIsLocalizedAndUnknownCodesFailClosed()
    {
        var chinese = Assert.Throws<InvalidCalculationResultException>(() =>
            MainViewModel.ValidateRemoteResultCode(
                "fmax_unreachable_all_zero",
                UiLanguage.ZhCn));
        var english = Assert.Throws<InvalidCalculationResultException>(() =>
            MainViewModel.ValidateRemoteResultCode(
                "fmax_unreachable_all_zero",
                UiLanguage.English));

        Assert.Equal(
            "该数据无效，CPU体质无法达到该频率，请调低Fmax后重试",
            chinese.Message);
        Assert.Equal("fmax_unreachable_all_zero", chinese.ResultCode);
        Assert.Contains("Lower FMax", english.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() =>
            MainViewModel.ValidateRemoteResultCode(
                "unsupported_result",
                UiLanguage.English));
        MainViewModel.ValidateRemoteResultCode(null, UiLanguage.English);
    }

    public async Task MaliciousMeasurementActionIsRejectedBeforeAnyHardwareWrite()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var malicious = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5 });
        var transport = new FakeTransport(ActionFixture.Verified(malicious));
        var executor = hardware.CreateExecutor(transport);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            executor.RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Empty(hardware.Backend.WriteHistory);
        Assert.Empty(hardware.Backend.FmaxWriteHistory);
        Assert.False(hardware.Workload.IsRunning);
        Assert.Equal(1, transport.CancelCalls);
    }

    public async Task VerifiedActionCannotRequestMoreThanOneBoundedEvidenceWindow()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var malicious = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            sampleCount: 513);
        var transport = new FakeTransport(ActionFixture.Verified(malicious));
        var executor = hardware.CreateExecutor(transport);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            executor.RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Empty(hardware.Backend.WriteHistory);
        Assert.Empty(hardware.Backend.FmaxWriteHistory);
        Assert.Equal(1, transport.CancelCalls);
    }

    public async Task VerifiedActionCannotApplyPositiveCoDuringMeasurement()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var malicious = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = 1, [1] = 0 });
        var transport = new FakeTransport(ActionFixture.Verified(malicious));
        var executor = hardware.CreateExecutor(transport);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            executor.RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Empty(hardware.Backend.WriteHistory);
        Assert.Empty(hardware.Backend.FmaxWriteHistory);
        Assert.Equal(1, transport.CancelCalls);
    }

    public async Task RepeatedVerifiedStateSkipsRedundantHardwareWrites()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
        };

        var result = await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(2, result.CapturedWindows.Count);
        Assert.Equal(2, hardware.TrackedBackend.OffsetWriteCalls);
        Assert.Equal(2, hardware.TrackedBackend.OffsetVerifyCalls);
        Assert.Equal(3, hardware.TrackedBackend.OffsetReadCalls);
        Assert.Equal(2, hardware.TrackedBackend.FmaxWriteCalls);
        Assert.Equal(5, hardware.TrackedBackend.FmaxReadCalls);
        Assert.Equal(2, transport.EvidenceCalls);
    }

    public async Task InvalidSignedCompletionIsReturnedOnlyAfterExactHardwareRestore()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var measurement = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            sequence: 1);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 2,
            resultCode: "fmax_unreachable_all_zero");
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResult = ActionFixture.Verified(complete),
        };

        var execution = await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await hardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.Equal(
            "fmax_unreachable_all_zero",
            execution.Result.ResultCode);
        Assert.Throws<InvalidCalculationResultException>(() =>
            MainViewModel.ValidateRemoteResultCode(
                execution.Result.ResultCode,
                UiLanguage.ZhCn));
    }

    public async Task RepeatedStateUsesFiveCombinedProcessInvocations()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
        };

        var result = await hardware.CreateExecutor(
                transport,
                useCombinedHardwareState: true)
            .RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None);

        Assert.Equal(2, result.CapturedWindows.Count);
        Assert.Equal(3, hardware.TrackedBackend.CombinedReadCalls);
        Assert.Equal(2, hardware.TrackedBackend.CombinedApplyCalls);
        Assert.Equal(5, hardware.TrackedBackend.CombinedProcessCalls);
        Assert.Equal(2, hardware.TrackedBackend.CombinedApplies.Count);
        Assert.Equal(offsets, hardware.TrackedBackend.CombinedApplies[0].Offsets);
        Assert.Equal(5250, hardware.TrackedBackend.CombinedApplies[0].FmaxMhz);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            hardware.TrackedBackend.CombinedApplies[1].Offsets);
        Assert.Equal(5225, hardware.TrackedBackend.CombinedApplies[1].FmaxMhz);
    }

    public async Task CombinedWindowEndReadStillDetectsOffsetDrift()
    {
        var hardware = await HardwareFixture.CreateAsync();
        hardware.TrackedBackend.CombinedReadTransform = (call, state) =>
            call == 2
                ? state with
                {
                    Offsets = new Dictionary<int, int>(state.Offsets)
                    {
                        [0] = -4,
                    },
                }
                : state;
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var measurement = ActionFixture.Measure(offsets, sequence: 1);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 2);
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResult = ActionFixture.Verified(complete),
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            hardware.CreateExecutor(
                    transport,
                    useCombinedHardwareState: true)
                .RunAsync(
                    hardware.StartRequest,
                    userDecision: null,
                    progress: null,
                    CancellationToken.None));

        Assert.Contains("measurement CO read-back", error.Message);
        Assert.Equal(0, transport.EvidenceCalls);
        Assert.Equal(2, hardware.TrackedBackend.CombinedReadCalls);
        Assert.Equal(2, hardware.TrackedBackend.CombinedApplyCalls);
        Assert.Equal(1, transport.CancelCalls);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task CombinedMismatchRetryReappliesTheFullExpectedState()
    {
        var hardware = await HardwareFixture.CreateAsync();
        hardware.TrackedBackend.CombinedApplyTransform = (call, state) =>
            call == 1 ? state with { FmaxMhz = 5250 } : state;
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var measurement = ActionFixture.Measure(
            offsets,
            sequence: 1,
            fmaxMhz: 5225);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 2);
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResult = ActionFixture.Verified(complete),
        };

        await hardware.CreateExecutor(
                transport,
                useCombinedHardwareState: true)
            .RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None);

        Assert.Equal(3, hardware.TrackedBackend.CombinedApplyCalls);
        Assert.Null(hardware.TrackedBackend.CombinedApplies[0].FmaxMhz);
        Assert.Equal(5225, hardware.TrackedBackend.CombinedApplies[1].FmaxMhz);
        Assert.Equal(offsets, hardware.TrackedBackend.CombinedApplies[1].Offsets);
    }

    public async Task LightWorkloadRemainsContinuousAcrossSignedMeasurementWindows()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var first = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            sequence: 1);
        var second = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -6, [1] = -8 },
            sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var runningDuringServerRoundTrips = new List<bool>();
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
            EvidenceSubmittedAsync = async (_, _, _) =>
            {
                await Task.Yield();
                runningDuringServerRoundTrips.Add(hardware.Workload.IsRunning);
            },
        };

        var result = await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(2, result.CapturedWindows.Count);
        Assert.Equal([true, true], runningDuringServerRoundTrips);
        Assert.Equal(1, hardware.Workload.StartCalls);
        Assert.Equal(1, hardware.Workload.StopCalls);
        Assert.False(hardware.TrackedBackend.OffsetWriteLoadStates[0]);
        Assert.True(hardware.TrackedBackend.OffsetWriteLoadStates[1]);
        Assert.False(hardware.TrackedBackend.OffsetWriteLoadStates[^1]);
        Assert.False(hardware.TrackedBackend.FmaxWriteLoadStates[0]);
        Assert.False(hardware.TrackedBackend.FmaxWriteLoadStates[^1]);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task UserDecisionEndsOneContinuousLoadSegmentBeforeAnotherStarts()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var measurement = ActionFixture.Measure(offsets, sequence: 1);
        var decision = ActionFixture.Decision(sequence: 2);
        var resumedMeasurement = ActionFixture.Measure(offsets, sequence: 3);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 4);
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(decision),
                ActionFixture.Verified(resumedMeasurement),
                ActionFixture.Verified(complete),
            ],
        };
        var stoppedDuringDecision = false;

        await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            (action, cancellationToken) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                stoppedDuringDecision = !hardware.Workload.IsRunning;
                return Task.FromResult(true);
            },
            progress: null,
            CancellationToken.None);

        Assert.True(stoppedDuringDecision);
        Assert.Equal(2, hardware.Workload.StartCalls);
        Assert.Equal(2, hardware.Workload.StopCalls);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task LostWorkloadDuringServerWaitAbortsInsteadOfRestarting()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
            EvidenceSubmittedAsync = async (call, _, cancellationToken) =>
            {
                if (call == 1)
                    await hardware.Workload.StopAsync(cancellationToken);
            },
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            hardware.CreateExecutor(transport).RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Contains("stopped unexpectedly", error.Message);
        Assert.Equal(1, hardware.Workload.StartCalls);
        Assert.Equal(1, transport.EvidenceCalls);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task ExplicitNoLoadWindowStopsContinuousLoadBeforeHardwareWrite()
    {
        var hardware = await HardwareFixture.CreateAsync(
            voltageRequiresWorkload: false);
        var first = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            sequence: 1);
        var second = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -6, [1] = -8 },
            sequence: 2,
            useLightWorkload: false);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var runningDuringServerRoundTrips = new List<bool>();
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
            EvidenceSubmittedAsync = (_, _, _) =>
            {
                runningDuringServerRoundTrips.Add(hardware.Workload.IsRunning);
                return Task.CompletedTask;
            },
        };

        await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal([true, false], runningDuringServerRoundTrips);
        Assert.Equal(1, hardware.Workload.StartCalls);
        Assert.False(hardware.TrackedBackend.OffsetWriteLoadStates[0]);
        Assert.False(hardware.TrackedBackend.OffsetWriteLoadStates[1]);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task ExternalDriftOfCachedOffsetsAbortsBeforeEvidenceSubmission()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
            EvidenceSubmittedAsync = async (call, _, cancellationToken) =>
            {
                if (call == 1)
                {
                    await hardware.Backend.SetOffsetsAsync(
                        new Dictionary<int, int> { [0] = -4, [1] = -8 },
                        cancellationToken);
                }
            },
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            hardware.CreateExecutor(transport).RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Contains("measurement CO read-back", error.Message);
        Assert.Equal(1, transport.EvidenceCalls);
        Assert.Equal(2, hardware.TrackedBackend.OffsetWriteCalls);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await hardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task ExternalDriftOfCachedFmaxAbortsBeforeEvidenceSubmission()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
            EvidenceSubmittedAsync = async (call, _, cancellationToken) =>
            {
                if (call == 1)
                {
                    await hardware.Backend.SetFmaxAsync(
                        5275,
                        cancellationToken);
                }
            },
        };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            hardware.CreateExecutor(transport).RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Contains("FMax changed", error.Message);
        Assert.Equal(1, transport.EvidenceCalls);
        Assert.Equal(2, hardware.TrackedBackend.FmaxWriteCalls);
        Assert.Equal(
            5225,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task FailedOffsetWriteDoesNotPopulateVerifiedStateCache()
    {
        var hardware = await HardwareFixture.CreateAsync();
        hardware.Backend.FailOnWriteNumber = 1;
        var offsets = new Dictionary<int, int> { [0] = -5, [1] = -8 };
        var first = ActionFixture.Measure(offsets, sequence: 1);
        var second = ActionFixture.Measure(offsets, sequence: 2);
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            sequence: 3);
        var transport = new FakeTransport(ActionFixture.Verified(first))
        {
            EvidenceResults =
            [
                ActionFixture.Verified(second),
                ActionFixture.Verified(complete),
            ],
        };

        var result = await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(2, result.CapturedWindows.Count);
        Assert.Equal(3, hardware.TrackedBackend.OffsetWriteCalls);
        Assert.Equal(2, hardware.TrackedBackend.OffsetVerifyCalls);
        Assert.Equal(2, hardware.Backend.WriteHistory.Count);
        Assert.Equal(-5, hardware.Backend.WriteHistory[0][0]);
        Assert.Equal(-8, hardware.Backend.WriteHistory[0][1]);
        Assert.Equal(0, hardware.Backend.WriteHistory[1][0]);
        Assert.Equal(0, hardware.Backend.WriteHistory[1][1]);
    }

    public async Task NetworkFailureRestoresExactPreRunOffsetsAndFmax()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var transport = new FakeTransport(
            ActionFixture.Verified(ActionFixture.Measure(
                new Dictionary<int, int> { [0] = -5, [1] = -8 })))
        {
            EvidenceError = new HttpRequestException("network unavailable"),
        };
        var executor = hardware.CreateExecutor(transport);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            executor.RunAsync(
                hardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await hardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.False(hardware.Workload.IsRunning);
        Assert.Equal(1, hardware.Workload.StopCalls);
        Assert.Equal(1, transport.CancelCalls);
        Assert.Contains(
            hardware.Backend.WriteHistory,
            offsets => offsets[0] == -5 && offsets[1] == -8);
        Assert.Equal(0, hardware.Backend.WriteHistory[^1][0]);
        Assert.Equal(0, hardware.Backend.WriteHistory[^1][1]);
    }

    public async Task SuccessfulCompletionUsesSignedServerRestoreTarget()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var measurement = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 });
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5275);
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResult = ActionFixture.Verified(complete),
        };
        var executor = hardware.CreateExecutor(transport);

        var result = await executor.RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(5275, result.RestoredFmaxMhz);
        Assert.Single(result.CapturedWindows);
        Assert.Equal(
            5275,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.Equal(0, transport.CancelCalls);
        Assert.False(hardware.Workload.IsRunning);
    }

    public async Task RestartedTerminalReplayRestoresProtectedInitialCoAndSignedFmax(
        long sequence)
    {
        var hardware = await HardwareFixture.CreateAsync();
        await hardware.Backend.SetOffsetsAsync(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            CancellationToken.None);
        await hardware.Backend.SetFmaxAsync(5275, CancellationToken.None);
        var replay = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5275,
            sequence);
        var transport = new FakeTransport(ActionFixture.Verified(replay));
        var request = hardware.StartRequest with
        {
            IsPendingResume = true,
            TerminalReplayOnly = true,
            ExactPayloadUtf8 = RemoteCalculationCanonicalizer.SerializeStartRequest(
                hardware.StartRequest),
        };

        var result = await hardware.CreateExecutor(transport).RunAsync(
            request,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        Assert.Equal(sequence, replay.Sequence);
        Assert.Equal(5275, result.RestoredFmaxMhz);
        Assert.Empty(result.CapturedWindows);
        Assert.Equal(0, transport.CancelCalls);
        Assert.Equal(
            5275,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await hardware.Backend.GetOffsetsAsync(CancellationToken.None));
    }

    public async Task ExpiredSequenceOneResumeIsCancelledBeforeHardwareExecution()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var measurement = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            sequence: 1);
        var transport = new FakeTransport(ActionFixture.Verified(
            measurement,
            issuedAt: DateTimeOffset.UnixEpoch,
            expiresAt: DateTimeOffset.UnixEpoch + TimeSpan.FromMinutes(1)))
        {
            CancelResult = ActionFixture.Verified(ActionFixture.Abort(
                new Dictionary<int, int> { [0] = 0, [1] = 0 },
                restoreFmaxMhz: 5225,
                reasonCode: "client_shutdown",
                sequence: 2)),
        };
        var request = hardware.StartRequest with
        {
            IsPendingResume = true,
            ExactPayloadUtf8 = RemoteCalculationCanonicalizer.SerializeStartRequest(
                hardware.StartRequest),
        };

        await Assert.ThrowsAsync<RemoteCalculationAbortedException>(() =>
            hardware.CreateExecutor(transport).RunAsync(
                request,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Equal(1, transport.CancelCalls);
        Assert.Equal(0, transport.EvidenceCalls);
        Assert.DoesNotContain(
            hardware.Backend.WriteHistory,
            offsets => offsets[0] == -5 || offsets[1] == -8);
    }

    private sealed class FakeTransport(
        VerifiedRemoteCalculationAction startAction)
        : IRemoteCalculationTransport
    {
        public VerifiedRemoteCalculationAction? EvidenceResult { get; init; }
        public IReadOnlyList<VerifiedRemoteCalculationAction>? EvidenceResults
        {
            get;
            init;
        }
        public Exception? EvidenceError { get; init; }
        public VerifiedRemoteCalculationAction? CancelResult { get; init; }
        public Func<int, RemoteCalculationEvidence, CancellationToken, Task>?
            EvidenceSubmittedAsync
        {
            get;
            init;
        }
        public int CancelCalls { get; private set; }
        public int EvidenceCalls { get; private set; }

        public Task<VerifiedRemoteCalculationAction> StartAsync(
            RemoteCalculationSessionStartRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(startAction);
        }

        public async Task<VerifiedRemoteCalculationAction> SubmitEvidenceAsync(
            RemoteCalculationEvidence evidence,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            EvidenceCalls++;
            if (EvidenceSubmittedAsync is not null)
            {
                await EvidenceSubmittedAsync(
                    EvidenceCalls,
                    evidence,
                    cancellationToken);
            }
            if (EvidenceError is not null)
                throw EvidenceError;
            if (EvidenceResults is not null)
            {
                if (EvidenceCalls > EvidenceResults.Count)
                    throw new InvalidOperationException();
                return EvidenceResults[EvidenceCalls - 1];
            }
            return EvidenceResult ?? throw new InvalidOperationException();
        }

        public Task<VerifiedRemoteCalculationAction> CancelAsync(
            string reasonCode,
            CancellationToken cancellationToken)
        {
            CancelCalls++;
            if (CancelResult is not null)
                return Task.FromResult(CancelResult);
            return Task.FromException<VerifiedRemoteCalculationAction>(
                new HttpRequestException("offline"));
        }
    }

    private sealed class TrackingHardwareBackend(
        MockCurveOptimizerBackend inner,
        Func<bool> isWorkloadRunning)
        : ICurveOptimizerBackend,
          IFrequencyLimitBackend,
          ICombinedHardwareStateBackend
    {
        public int OffsetReadCalls { get; private set; }
        public int OffsetWriteCalls { get; private set; }
        public int OffsetVerifyCalls { get; private set; }
        public int FmaxReadCalls { get; private set; }
        public int FmaxWriteCalls { get; private set; }
        public int CombinedReadCalls { get; private set; }
        public int CombinedApplyCalls { get; private set; }
        public int CombinedProcessCalls => CombinedReadCalls + CombinedApplyCalls;
        public List<bool> OffsetWriteLoadStates { get; } = [];
        public List<bool> FmaxWriteLoadStates { get; } = [];
        public List<CombinedApplyCall> CombinedApplies { get; } = [];
        public Func<int, HardwareControlState, HardwareControlState>?
            CombinedReadTransform
        { get; set; }
        public Func<int, HardwareControlState, HardwareControlState>?
            CombinedApplyTransform
        { get; set; }

        public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
            CancellationToken cancellationToken)
        {
            OffsetReadCalls++;
            return inner.GetOffsetsAsync(cancellationToken);
        }

        public Task SetOffsetsAsync(
            IReadOnlyDictionary<int, int> offsets,
            CancellationToken cancellationToken)
        {
            OffsetWriteCalls++;
            OffsetWriteLoadStates.Add(isWorkloadRunning());
            return inner.SetOffsetsAsync(offsets, cancellationToken);
        }

        public Task VerifyOffsetsAsync(
            IReadOnlyDictionary<int, int> expected,
            CancellationToken cancellationToken)
        {
            OffsetVerifyCalls++;
            return inner.VerifyOffsetsAsync(expected, cancellationToken);
        }

        public Task<CoreTopology> GetEnabledCoreMappingAsync(
            CancellationToken cancellationToken) =>
            inner.GetEnabledCoreMappingAsync(cancellationToken);

        public Task<int> GetFmaxAsync(CancellationToken cancellationToken)
        {
            FmaxReadCalls++;
            return inner.GetFmaxAsync(cancellationToken);
        }

        public Task SetFmaxAsync(
            int megahertz,
            CancellationToken cancellationToken)
        {
            FmaxWriteCalls++;
            FmaxWriteLoadStates.Add(isWorkloadRunning());
            return inner.SetFmaxAsync(megahertz, cancellationToken);
        }

        public async Task<HardwareControlState> ReadHardwareStateAsync(
            CancellationToken cancellationToken)
        {
            CombinedReadCalls++;
            var state = new HardwareControlState(
                await inner.GetOffsetsAsync(cancellationToken),
                await inner.GetFmaxAsync(cancellationToken));
            return CombinedReadTransform?.Invoke(CombinedReadCalls, state) ?? state;
        }

        public async Task<HardwareControlState> ApplyAndReadHardwareStateAsync(
            IReadOnlyDictionary<int, int>? offsets,
            int? fmaxMhz,
            CancellationToken cancellationToken)
        {
            CombinedApplyCalls++;
            CombinedApplies.Add(new CombinedApplyCall(
                offsets is null ? null : new Dictionary<int, int>(offsets),
                fmaxMhz));
            if (offsets is not null)
                await SetOffsetsAsync(offsets, cancellationToken);
            if (fmaxMhz is int targetFmax)
                await SetFmaxAsync(targetFmax, cancellationToken);
            var state = new HardwareControlState(
                await inner.GetOffsetsAsync(cancellationToken),
                await inner.GetFmaxAsync(cancellationToken));
            return CombinedApplyTransform?.Invoke(CombinedApplyCalls, state) ?? state;
        }
    }
```
