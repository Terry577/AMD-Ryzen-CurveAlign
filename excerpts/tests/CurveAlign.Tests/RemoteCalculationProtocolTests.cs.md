# `tests/CurveAlign.Tests/RemoteCalculationProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task MaliciousActionsAreRejectedBeforeAnyHardwareWrite()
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

    public async Task CompleteCoAndFmaxWritesAreReadBackAndExactlyRestored()
    {
        var hardware = await HardwareFixture.CreateAsync();
        var measurement = ActionFixture.Measure(
            new Dictionary<int, int> { [0] = -5, [1] = -8 });
        var complete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225);
        var transport = new FakeTransport(ActionFixture.Verified(measurement))
        {
            EvidenceResult = ActionFixture.Verified(complete),
        };

        var execution = await hardware.CreateExecutor(transport).RunAsync(
            hardware.StartRequest,
            userDecision: null,
            progress: null,
            CancellationToken.None);

        var captured = Assert.Single(execution.CapturedWindows);
        Assert.Equal(
            new Dictionary<int, int> { [0] = -5, [1] = -8 },
            captured.Evidence.ActualOffsets);
        Assert.Equal(5250, captured.Evidence.ActualFmaxMhz);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            execution.RestoredOffsets);
        Assert.Equal(5225, execution.RestoredFmaxMhz);
        Assert.Collection(
            hardware.Backend.WriteHistory,
            applied => Assert.Equal(
                new Dictionary<int, int> { [0] = -5, [1] = -8 },
                applied),
            restored => Assert.Equal(
                new Dictionary<int, int> { [0] = 0, [1] = 0 },
                restored));
        Assert.Equal([5250, 5225], hardware.Backend.FmaxWriteHistory);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await hardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await hardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.False(hardware.Workload.IsRunning);
        Assert.Equal(0, transport.CancelCalls);

        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var combinedBackend = new MockCurveOptimizerBackend(topology, 5225);
        var combinedResult = await HardwareConfigurationApplier.ApplyAsync(
            combinedBackend,
            new Dictionary<int, int> { [0] = -13, [1] = -20 },
            combinedBackend,
            5275,
            CancellationToken.None);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            combinedResult.PreviousOffsets);
        Assert.Equal(5225, combinedResult.PreviousFmaxMhz);
        Assert.Equal(5275, combinedResult.AppliedFmaxMhz);

        var rollbackBackend = new MockCurveOptimizerBackend(topology, 5225)
        {
            FailNextFmaxWriteValue = 5275,
        };
        var applyFailure = await Assert.ThrowsAsync<HardwareConfigurationApplyException>(() =>
            HardwareConfigurationApplier.ApplyAsync(
                rollbackBackend,
                new Dictionary<int, int> { [0] = -13, [1] = -20 },
                rollbackBackend,
                5275,
                CancellationToken.None));
        Assert.True(applyFailure.RollbackSucceeded);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await rollbackBackend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await rollbackBackend.GetFmaxAsync(CancellationToken.None));
    }

    public async Task NetworkCancellationAndInvalidCompletionRestoreExactHardware()
    {
        var recoveryHardware = await HardwareFixture.CreateAsync();
        var networkTransport = new FakeTransport(
            ActionFixture.Verified(ActionFixture.Measure(
                new Dictionary<int, int> { [0] = -5, [1] = -8 })))
        {
            EvidenceError = new HttpRequestException("network unavailable"),
        };
        var recoveryExecutor = recoveryHardware.CreateExecutor(networkTransport);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            recoveryExecutor.RunAsync(
                recoveryHardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None));

        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await recoveryHardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await recoveryHardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.False(recoveryHardware.Workload.IsRunning);
        Assert.Equal(1, recoveryHardware.Workload.StopCalls);
        Assert.Equal(1, networkTransport.CancelCalls);
        Assert.Contains(
            recoveryHardware.Backend.WriteHistory,
            offsets => offsets[0] == -5 && offsets[1] == -8);
        Assert.Equal(0, recoveryHardware.Backend.WriteHistory[^1][0]);
        Assert.Equal(0, recoveryHardware.Backend.WriteHistory[^1][1]);

        var cancelledHardware = await HardwareFixture.CreateAsync();
        var cancelledTransport = new FakeTransport(
            ActionFixture.Verified(ActionFixture.Measure(
                new Dictionary<int, int> { [0] = -5, [1] = -8 })))
        {
            EvidenceError = new OperationCanceledException("user stopped"),
            CancelResult = ActionFixture.Verified(ActionFixture.Abort(
                new Dictionary<int, int> { [0] = 0, [1] = 0 },
                restoreFmaxMhz: 5225,
                reasonCode: "user_cancelled")),
        };
        var cancellation = await Assert.ThrowsAsync<
            RemoteCalculationAbortedException>(() =>
                cancelledHardware.CreateExecutor(cancelledTransport).RunAsync(
                    cancelledHardware.StartRequest,
                    userDecision: null,
                    progress: null,
                    CancellationToken.None));

        Assert.Equal("user_cancelled", cancellation.ReasonCode);
        Assert.Equal(1, cancelledTransport.CancelCalls);
        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await cancelledHardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await cancelledHardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.False(cancelledHardware.Workload.IsRunning);

        var invalidHardware = await HardwareFixture.CreateAsync();
        var invalidComplete = ActionFixture.Complete(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            restoreFmaxMhz: 5225,
            resultCode: "fmax_unreachable_all_zero");
        var invalidTransport = new FakeTransport(ActionFixture.Verified(
            ActionFixture.Measure(
                new Dictionary<int, int> { [0] = -5, [1] = -8 })))
        {
            EvidenceResult = ActionFixture.Verified(invalidComplete),
        };

        var invalidExecution = await invalidHardware.CreateExecutor(invalidTransport)
            .RunAsync(
                invalidHardware.StartRequest,
                userDecision: null,
                progress: null,
                CancellationToken.None);

        Assert.Equal(
            new Dictionary<int, int> { [0] = 0, [1] = 0 },
            await invalidHardware.Backend.GetOffsetsAsync(CancellationToken.None));
        Assert.Equal(
            5225,
            await invalidHardware.Backend.GetFmaxAsync(CancellationToken.None));
        Assert.Throws<InvalidCalculationResultException>(() =>
            MainViewModel.ValidateRemoteResultCode(
                invalidExecution.Result.ResultCode,
                UiLanguage.ZhCn));
    }

    private sealed class FakeTransport(
        VerifiedRemoteCalculationAction startAction)
        : IRemoteCalculationTransport
    {
        public VerifiedRemoteCalculationAction? EvidenceResult { get; init; }
        public Exception? EvidenceError { get; init; }
        public VerifiedRemoteCalculationAction? CancelResult { get; init; }
        public int CancelCalls { get; private set; }

        public Task<VerifiedRemoteCalculationAction> StartAsync(
            RemoteCalculationSessionStartRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(startAction);
        }

        public Task<VerifiedRemoteCalculationAction> SubmitEvidenceAsync(
            RemoteCalculationEvidence evidence,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (EvidenceError is not null)
                return Task.FromException<VerifiedRemoteCalculationAction>(
                    EvidenceError);
            if (EvidenceResult is not null)
                return Task.FromResult(EvidenceResult);
            return Task.FromException<VerifiedRemoteCalculationAction>(
                new InvalidOperationException("No evidence response configured."));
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
```
