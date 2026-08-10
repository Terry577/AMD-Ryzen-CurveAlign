# `tests/CurveAlign.Cloud.Tests/OrphanCalculationReconciliationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task UntrustedControlOutcomesLeaveOrphanStateUnchanged(
        ControlOutcome outcome)
    {
        await using var fixture = await OrphanFixture.CreateAsync();
        if (fixture is null)
            return;

        var before = await fixture.ReadFootprintAsync();
        var transport = new AssignmentStateTransport(outcome);
        var service = fixture.CreateReconciliationService(transport);

        switch (outcome)
        {
            case ControlOutcome.AssignmentPresent:
                await Assert.ThrowsAsync<OrphanNodeStatePresentException>(() =>
                    service.ReconcileAsync(
                        fixture.SessionId,
                        fixture.Assignment.AssignmentId,
                        fixture.Current.Sequence,
                        fixture.Current.TranscriptHash,
                        DateTimeOffset.UtcNow,
                        TestContext.Current.CancellationToken));
                break;
            case ControlOutcome.RouteNotFound:
            case ControlOutcome.NodeUnreachable:
                await Assert.ThrowsAsync<HttpRequestException>(() =>
                    service.ReconcileAsync(
                        fixture.SessionId,
                        fixture.Assignment.AssignmentId,
                        fixture.Current.Sequence,
                        fixture.Current.TranscriptHash,
                        DateTimeOffset.UtcNow,
                        TestContext.Current.CancellationToken));
                break;
            case ControlOutcome.InvalidData:
                await Assert.ThrowsAsync<InvalidDataException>(() =>
                    service.ReconcileAsync(
                        fixture.SessionId,
                        fixture.Assignment.AssignmentId,
                        fixture.Current.Sequence,
                        fixture.Current.TranscriptHash,
                        DateTimeOffset.UtcNow,
                        TestContext.Current.CancellationToken));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome));
        }

        Assert.Equal(1, transport.StateRequestCount);
        Assert.Equal(before, await fixture.ReadFootprintAsync());
    }

    public async Task MainOrphanRejectsLateNodeCallbackAndRollsBackEverything()
    {
        await using var fixture = await OrphanFixture.CreateAsync();
        if (fixture is null)
            return;

        var service = fixture.CreateReconciliationService(
            new AssignmentStateTransport(ControlOutcome.AssignmentMissing));
        var reconciled = await service.ReconcileAsync(
            fixture.SessionId,
            fixture.Assignment.AssignmentId,
            fixture.Current.Sequence,
            fixture.Current.TranscriptHash,
            DateTimeOffset.UtcNow,
            TestContext.Current.CancellationToken);
        Assert.Equal(fixture.Current.Sequence + 1, reconciled.Sequence);

        var terminalAssignment = await fixture.Nodes.FindAssignmentByIdAsync(
            fixture.Assignment.AssignmentId,
            TestContext.Current.CancellationToken);
        Assert.NotNull(terminalAssignment);
        Assert.Equal("cancelled", terminalAssignment.Status);
        var terminal = await fixture.Sessions.ReplayTerminalStartAsync(
            terminalAssignment,
            TestContext.Current.CancellationToken);
        var beforeLateCallback = await fixture.ReadFootprintAsync();
        Assert.Equal(
            $"main:orphan:{fixture.Assignment.AssignmentId:N}:{terminal.Sequence}",
            beforeLateCallback.TerminalDecisionToken);
        Assert.Equal(0, beforeLateCallback.ConfigurationCount);
        Assert.Equal(0, beforeLateCallback.QualityCandidateCount);

        var lateCallbackId = Guid.NewGuid();
        var callback = fixture.CreateLateCallback(
            terminalAssignment,
            terminal,
            lateCallbackId);
        var callbacks = new ComputeNodeCallbackRepository(
            fixture.DataSource,
            Json);

        await Assert.ThrowsAsync<NodeCallbackConflictException>(() =>
            callbacks.PersistAsync(
                terminalAssignment,
                callback,
                TestContext.Current.CancellationToken));

        Assert.Equal(beforeLateCallback, await fixture.ReadFootprintAsync());
        Assert.Equal(0, await fixture.CountCallbackAsync(lateCallbackId));
    }
```
