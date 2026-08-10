# `src/CurveAlign.Cloud.Api/Infrastructure/OrphanCalculationReconciliationService.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task<OrphanReconciliationResult> ReconcileAsync(
        Guid sessionId,
        Guid assignmentId,
        long expectedSequence,
        string expectedTranscriptHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var assignment = await assignments.FindAssignmentByIdAsync(
            assignmentId,
            cancellationToken) ??
            throw new OrphanReconciliationConflictException(
                "The expected compute assignment does not exist in Cloud.");
        if (assignment.SessionId != sessionId ||
            assignment.ExecutorKind != "node" ||
            assignment.Node is null)
            throw new OrphanReconciliationConflictException(
                "The expected session is not bound to a remote compute node.");

        // The control response deliberately uses 200 + exists=false. A 404,
        // unreachable node, old node without the route, or invalid JSON throws
        // and therefore cannot authorize any database mutation.
        var nodeState = await transport.GetAssignmentStateAsync(
            assignment,
            cancellationToken);
        if (nodeState.Exists)
            throw new OrphanNodeStatePresentException(
                $"The compute node still retains the assignment in '{nodeState.Status}' state.");

        return await sessions.ReconcileMissingNodeAsync(
            assignment,
            expectedSequence,
            expectedTranscriptHash,
            now,
            engine,
            cancellationToken);
    }
```
