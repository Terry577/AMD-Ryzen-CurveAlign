# `tests/CurveAlign.Tests/RemoteCalculationProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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

    private sealed class FakeTransport(
        VerifiedRemoteCalculationAction startAction)
        : IRemoteCalculationTransport
    {
        public VerifiedRemoteCalculationAction? EvidenceResult { get; init; }
        public Exception? EvidenceError { get; init; }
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
            return Task.FromResult(EvidenceResult ?? throw new InvalidOperationException());
        }

        public Task<VerifiedRemoteCalculationAction> CancelAsync(
            string reasonCode,
            CancellationToken cancellationToken)
        {
            CancelCalls++;
            return Task.FromException<VerifiedRemoteCalculationAction>(
                new HttpRequestException("offline"));
        }
    }
```
