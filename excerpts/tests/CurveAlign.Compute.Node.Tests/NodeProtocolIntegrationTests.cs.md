# `tests/CurveAlign.Compute.Node.Tests/NodeProtocolIntegrationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void SharedDeadlinePolicyUsesSamplingPlanAndFixedGrace()
    {
        var issuedAt = new DateTimeOffset(
            2026,
            8,
            10,
            0,
            0,
            0,
            TimeSpan.Zero);
        var progress = new DecisionProgress("measure", 10);
        var defaultMeasurement = new MeasureVoltageWindowDecision(
            "ca1:1",
            1,
            progress,
            new Dictionary<int, int> { [0] = 0 },
            5225,
            0,
            0,
            500,
            100,
            16,
            true);
        var maximumMeasurement = defaultMeasurement with
        {
            SettleMilliseconds = 60_000,
            SampleIntervalMilliseconds = 5_000,
            SampleCount = 25,
        };
        var userDecision = new AwaitUserDecisionDecision(
            "ca1:2",
            2,
            progress,
            "continue",
            1_200_000,
            1_150_000);

        Assert.Equal(
            issuedAt.AddSeconds(62),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                defaultMeasurement,
                issuedAt));
        Assert.Equal(
            issuedAt.AddSeconds(240),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                maximumMeasurement,
                issuedAt));
        Assert.Equal(
            issuedAt.AddMinutes(10),
            CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                userDecision,
                issuedAt));
        Assert.True(CalculationActionDeadlinePolicy.RequiresEvidence(
            defaultMeasurement));
        Assert.True(CalculationActionDeadlinePolicy.RequiresEvidence(
            userDecision));
        Assert.Equal(
            600_000,
            CalculationActionDeadlinePolicy.MaximumActionLifetimeMilliseconds);
    }

    public async Task RawCallbackSnapshotHashFixtureIsStable()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            "callback-snapshot-hash-v1.json");
        var body = await File.ReadAllTextAsync(
            path,
            TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(body);
        var declared = document.RootElement
            .GetProperty("snapshotSha256")
            .GetString();
        var observed = CalculationProtocolCanonicalizer.Sha256(
            document.RootElement.GetProperty("snapshot").GetRawText());
        Assert.Equal(declared, observed);
    }

    public async Task CorruptRetainedStateFailsInitializationAndReadinessClosed()
    {
        var root = NodeFactory.CreateRoot();
        var stateDirectory = Path.Combine(root, "state");
        var assignmentDirectory = Path.Combine(stateDirectory, "assignments");
        Directory.CreateDirectory(assignmentDirectory);
        var corruptPath = Path.Combine(
            assignmentDirectory,
            $"{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(
            corruptPath,
            "{ invalid-state",
            TestContext.Current.CancellationToken);
        var store = new AtomicStateStore(
            Options.Create(new NodeOptions { StateDirectory = stateDirectory }),
            WebJson,
            NullLogger<AtomicStateStore>.Instance);

        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                store.InitializeAsync(TestContext.Current.CancellationToken));
            Assert.False(store.IsReady);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite,
                    File.GetUnixFileMode(corruptPath));
                Assert.Equal(
                    UnixFileMode.UserRead |
                    UnixFileMode.UserWrite |
                    UnixFileMode.UserExecute,
                    File.GetUnixFileMode(assignmentDirectory));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    public async Task ClientReportedStartTimeDoesNotControlTrustedCallbackTimeline(
        int clientOffsetHours)
    {
        using var factory = new NodeFactory();
        factory.Callback.Acknowledge = true;
        using var client = factory.CreateClient();
        // Model a small main-node clock lead. Node timestamps must remain
        // monotonic from the trusted main-node start rather than local wall
        // clock alone.
        var trustedStartedAt = DateTimeOffset.UtcNow.AddSeconds(2);
        var fixture = await ReserveAsync(
            factory,
            client,
            clientStartedAt: trustedStartedAt.AddHours(clientOffsetHours),
            trustedStartedAt: trustedStartedAt);

        var action = await StartAsync(client, fixture);
        using var cancel = await CancelAsync(client, fixture, action);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var callback = factory.Callback.LastRequest ??
            throw new InvalidOperationException("The terminal callback was not observed.");
        Assert.Equal("cancelled", callback.Status);
        Assert.Equal(trustedStartedAt, callback.Snapshot.StartedAt);
        Assert.True(callback.Snapshot.UpdatedAt >= callback.Snapshot.StartedAt);
        Assert.Equal(callback.Snapshot.UpdatedAt, callback.OccurredAt);
        Assert.True(callback.Snapshot.CurrentAction.IssuedAt >= trustedStartedAt);
        Assert.Equal(
            fixture.Start.StartedAt,
            callback.Snapshot.ClientStartRequest
                .GetProperty("startedAt")
                .GetDateTimeOffset());
    }

    public async Task TerminalCallbackAckDeletesSessionAndAssignment()
    {
        using var factory = new NodeFactory();
        using var client = factory.CreateClient();
        var fixture = await ReserveAsync(factory, client);
        var action = await StartAsync(client, fixture);
        await WaitUntilAsync(() => factory.Callback.RequestCount > 0);
        factory.Callback.Acknowledge = true;
        using var cancel = await CancelAsync(client, fixture, action);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var store = factory.Services.GetRequiredService<AtomicStateStore>();
        await WaitUntilAsync(async () =>
            await store.ReadSessionAsync(
                action.SessionId,
                TestContext.Current.CancellationToken) is null);
        Assert.Null(await store.ReadAssignmentAsync(
            fixture.Assignment.AssignmentId,
            TestContext.Current.CancellationToken));
    }

    public async Task ConcurrentTerminalAckDeliveryDeletesStateExactlyOnce()
    {
        using var factory = new NodeFactory();
        using var client = factory.CreateClient();
        var fixture = await ReserveAsync(factory, client);
        var action = await StartAsync(client, fixture);
        await WaitUntilAsync(() => factory.Callback.RequestCount > 0);
        using var cancel = await CancelAsync(client, fixture, action);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, cancel.StatusCode);
        var beforeAck = factory.Callback.RequestCount;
        factory.Callback.Acknowledge = true;
        var callbacks = factory.Services
            .GetRequiredService<CallbackDeliveryService>();

        var delivered = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            callbacks.TryDeliverAsync(
                action.SessionId,
                force: true,
                TestContext.Current.CancellationToken)));

        Assert.All(delivered, Assert.True);
        Assert.Equal(beforeAck + 1, factory.Callback.RequestCount);
        var store = factory.Services.GetRequiredService<AtomicStateStore>();
        Assert.Null(await store.ReadSessionAsync(
            action.SessionId,
            TestContext.Current.CancellationToken));
        Assert.Null(await store.ReadAssignmentAsync(
            fixture.Assignment.AssignmentId,
            TestContext.Current.CancellationToken));
    }

    public async Task TerminalResponseWaitsForAckAndSameCancellationCanRetry()
    {
        using var factory = new NodeFactory();
        using var client = factory.CreateClient();
        var fixture = await ReserveAsync(factory, client);
        var action = await StartAsync(client, fixture);
        await WaitUntilAsync(() => factory.Callback.RequestCount > 0);

        using var rejected = await CancelAsync(client, fixture, action);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        var store = factory.Services.GetRequiredService<AtomicStateStore>();
        var retained = await store.ReadSessionAsync(
            action.SessionId,
            TestContext.Current.CancellationToken);
        Assert.NotNull(retained);
        Assert.Equal("cancelled", retained.Status);
        Assert.NotNull(retained.PendingCallback);
        Assert.NotNull(await store.ReadAssignmentAsync(
            fixture.Assignment.AssignmentId,
            TestContext.Current.CancellationToken));

        factory.Callback.Acknowledge = true;
        using var accepted = await CancelAsync(client, fixture, action);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var terminal = await ReadActionAsync(accepted);
        Assert.Equal("abort", terminal.ActionType);
        Assert.Null(await store.ReadSessionAsync(
            action.SessionId,
            TestContext.Current.CancellationToken));
        Assert.Null(await store.ReadAssignmentAsync(
            fixture.Assignment.AssignmentId,
            TestContext.Current.CancellationToken));
    }

    public async Task RestartRecoversRetainedTerminalCallbackAndDeletesAfterAck()
    {
        var root = NodeFactory.CreateRoot();
        try
        {
            Guid sessionId;
            Guid assignmentId;
            await using (var first = new NodeFactory(root: root))
            {
                using var client = first.CreateClient();
                var fixture = await ReserveAsync(first, client);
                var action = await StartAsync(client, fixture);
                using var cancel = await CancelAsync(client, fixture, action);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, cancel.StatusCode);
                await WaitUntilAsync(() => first.Callback.RequestCount >= 2);
                sessionId = action.SessionId;
                assignmentId = fixture.Assignment.AssignmentId;
                Assert.NotNull(await first.Services
                    .GetRequiredService<AtomicStateStore>()
                    .ReadSessionAsync(
                        sessionId,
                        TestContext.Current.CancellationToken));
            }

            await using var restarted = new NodeFactory(root: root);
            _ = restarted.CreateClient();
            restarted.Callback.Acknowledge = true;
            var delivered = await restarted.Services
                .GetRequiredService<CallbackDeliveryService>()
                .TryDeliverAsync(
                    sessionId,
                    force: true,
                    TestContext.Current.CancellationToken);
            Assert.True(delivered);
            var store = restarted.Services.GetRequiredService<AtomicStateStore>();
            Assert.Null(await store.ReadSessionAsync(
                sessionId,
                TestContext.Current.CancellationToken));
            Assert.Null(await store.ReadAssignmentAsync(
                assignmentId,
                TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    public async Task DeadlineBoundaryExpiresAtExactInstantButNotBefore()
    {
        using var factory = new NodeFactory();
        using var client = factory.CreateClient();
        var fixture = await ReserveAsync(factory, client);
        var action = await StartAsync(client, fixture);
        var sessions = factory.Services
            .GetRequiredService<CalculationSessionService>();

        Assert.False(await sessions.TryExpireAsync(
            action.SessionId,
            action.ExpiresAt.AddTicks(-1),
            TestContext.Current.CancellationToken));
        Assert.True(await sessions.TryExpireAsync(
            action.SessionId,
            action.ExpiresAt,
            TestContext.Current.CancellationToken));
        Assert.False(await sessions.TryExpireAsync(
            action.SessionId,
            action.ExpiresAt,
            TestContext.Current.CancellationToken));

        var retained = await factory.Services
            .GetRequiredService<AtomicStateStore>()
            .ReadSessionAsync(
                action.SessionId,
                TestContext.Current.CancellationToken);
        Assert.NotNull(retained);
        Assert.Equal("cancelled", retained.Status);
        Assert.Equal(
            CalculationCancellationReasons.SessionExpired,
            retained.ErrorCode);
    }

    private static async Task<SignedCalculationAction> ReadActionAsync(
        HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<SignedCalculationAction>(
            WebJson,
            TestContext.Current.CancellationToken) ??
            throw new InvalidOperationException();
    }

    private static string SerializeStart(
        CalculationSessionStartRequest start,
        string calculationProtocolVersion)
    {
        var node = JsonSerializer.SerializeToNode(start, WebJson)?.AsObject() ??
            throw new InvalidOperationException();
        if (calculationProtocolVersion == CalculationProtocol.Version20)
            node.Remove("uploadHardwareDataRequested");
        return node.ToJsonString(WebJson);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new TimeoutException("The expected node state did not arrive.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (!await condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
                throw new TimeoutException("The expected node state did not arrive.");
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
    }
```
