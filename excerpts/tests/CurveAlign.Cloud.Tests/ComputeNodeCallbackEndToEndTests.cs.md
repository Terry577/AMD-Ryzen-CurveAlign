# `tests/CurveAlign.Cloud.Tests/ComputeNodeCallbackEndToEndTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task ValidCompletePersistsSignedResultAndAckRetryIsIdempotent()
    {
        await using var fixture = await CallbackFixture.CreateAsync();
        if (!fixture.Available)
            return;

        var signedResult = fixture.Result(offset0: -10, resultCode: null);
        var callback = fixture.CompleteCallback(signedResult, signedResult);
        using (var response = await fixture.PostAsync(callback))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(1, await fixture.CountAsync(
            "calculation_sessions", "id", fixture.Assignment.SessionId));
        Assert.Equal(1, await fixture.CountAsync(
            "device_configurations", "source_session_id",
            fixture.Assignment.SessionId));
        Assert.Equal(1, await fixture.CountCallbacksAsync(
            callback.CallbackId, acknowledged: true));
        Assert.Equal("completed", await fixture.AssignmentStatusAsync());
        Assert.Equal("completed", await fixture.SessionStatusAsync());

        // The first ACK response may be lost. Replaying the exact callback ID
        // returns the same ACK without duplicating configuration/session rows.
        using (var retry = await fixture.PostAsync(callback))
            Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(1, await fixture.CountAsync(
            "calculation_sessions", "id", fixture.Assignment.SessionId));
        Assert.Equal(1, await fixture.CountAsync(
            "device_configurations", "source_session_id",
            fixture.Assignment.SessionId));
        Assert.Equal(1, await fixture.CountCallbacksAsync(
            callback.CallbackId, acknowledged: true));
    }

    public async Task SessionExpiredCallbackRejectsMismatchedEvidenceActionType()
    {
        await using var fixture = await CallbackFixture.CreateAsync();
        if (!fixture.Available)
            return;

        using var response = await fixture.PostAsync(
            fixture.SessionExpiredCallback(mismatchedActionType: true));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("reserved", await fixture.AssignmentStatusAsync());
        Assert.Equal(0, await fixture.CountCallbacksForAssignmentAsync());
        Assert.Equal(0, await fixture.CountAsync(
            "calculation_sessions",
            "id",
            fixture.Assignment.SessionId));
    }

    public async Task TrustedContributionCheckpointsMergeIntoPersistedResultOnly()
    {
        await using var fixture = await CallbackFixture.CreateAsync();
        if (!fixture.Available)
            return;

        var signedResult = fixture.Result(offset0: -10, resultCode: null);
        var compactCallback = fixture.CompleteCallback(
            signedResult,
            signedResult);
        var callback = fixture.WithTrustedContributionCheckpoints(
            compactCallback,
            TrustedCheckpointMutation.None);

        using var response = await fixture.PostAsync(callback);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(68, await fixture.StoredResultCheckpointCountAsync());
        Assert.Equal(0, await fixture.SignedResultCheckpointCountAsync());
    }

    public async Task TrustedContributionFieldsRejectLegacyProtocol()
    {
        await using var fixture = await CallbackFixture.CreateAsync(
            clientVersion: "0.7.1");
        if (!fixture.Available)
            return;

        var result = fixture.Result(offset0: -10, resultCode: null);
        var callback = fixture.WithTrustedContributionCheckpoints(
            fixture.CompleteCallback(result, result),
            TrustedCheckpointMutation.None);

        using var response = await fixture.PostAsync(callback);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, await fixture.CountCallbacksForAssignmentAsync());
    }

    public async Task LegacyNodeWithoutTrustedFieldsStillCompletes()
    {
        await using var fixture = await CallbackFixture.CreateAsync();
        if (!fixture.Available)
            return;

        var result = fixture.Result(offset0: -10, resultCode: null);
        using var response = await fixture.PostAsync(
            fixture.CompleteCallback(result, result));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await fixture.StoredResultCheckpointCountAsync());
    }

    public async Task SignedCompleteRejectsEverySnapshotResultMutationBeforeWrites()
    {
        await using var fixture = await CallbackFixture.CreateAsync();
        if (!fixture.Available)
            return;

        var signed = fixture.Result(
            offset0: 0,
            resultCode: RemoteCalculationEngine.AllZeroAlignmentResultCode);
        var configuration = Assert.Single(signed.Configurations);
        var mutations = new CalculationResult[]
        {
            signed with
            {
                Configurations =
                [
                    configuration with
                    {
                        Offsets = new Dictionary<int, int>
                        {
                            [0] = -10,
                            [1] = 0,
                        },
                    },
                ],
            },
            signed with { ResultCode = null },
            signed with
            {
                Configurations =
                [configuration with { ConfigurationId = "forged-id" }],
            },
            signed with { EffectiveFmaxMhz = signed.EffectiveFmaxMhz + 25 },
        };

        foreach (var mutation in mutations)
        {
            var callback = fixture.CompleteCallback(signed, mutation);
            using var response = await fixture.PostAsync(callback);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                response.StatusCode);
            Assert.Contains("node_callback_invalid",
                await response.Content.ReadAsStringAsync(
                    TestContext.Current.CancellationToken),
                StringComparison.Ordinal);
        }

        Assert.Equal(0, await fixture.CountAsync(
            "calculation_sessions", "id", fixture.Assignment.SessionId));
        Assert.Equal(0, await fixture.CountAsync(
            "device_configurations", "source_session_id",
            fixture.Assignment.SessionId));
        Assert.Equal(0, await fixture.CountCallbacksForAssignmentAsync());
        Assert.Equal("reserved", await fixture.AssignmentStatusAsync());
    }

    public async Task AbortMismatchAndStaleRunningCannotCorruptTerminalState()
    {
        await using var abortFixture = await CallbackFixture.CreateAsync();
        if (!abortFixture.Available)
            return;
        var abort = abortFixture.AbortCallback(
            CalculationCancellationReasons.UserCancelled,
            CalculationCancellationReasons.ExecutorFailure);
        using (var response = await abortFixture.PostAsync(abort))
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                response.StatusCode);
        Assert.Equal(0, await abortFixture.CountAsync(
            "calculation_sessions", "id", abortFixture.Assignment.SessionId));
        Assert.Equal(0, await abortFixture.CountCallbacksForAssignmentAsync());
        Assert.Equal("reserved", await abortFixture.AssignmentStatusAsync());

        await abortFixture.ResetStateAsync();
        await abortFixture.RecreateAssignmentAsync();
        var result = abortFixture.Result(offset0: -10, resultCode: null);
        var complete = abortFixture.CompleteCallback(result, result);
        using (var response = await abortFixture.PostAsync(complete))
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var stale = abortFixture.RunningCallback();
        using (var response = await abortFixture.PostAsync(stale))
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("completed", await abortFixture.AssignmentStatusAsync());
        Assert.Equal("completed", await abortFixture.SessionStatusAsync());
        Assert.Equal(1, await abortFixture.CountAsync(
            "device_configurations", "source_session_id",
            abortFixture.Assignment.SessionId));
    }
```
