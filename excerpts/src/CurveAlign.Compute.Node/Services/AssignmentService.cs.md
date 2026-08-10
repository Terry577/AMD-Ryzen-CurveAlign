# `src/CurveAlign.Compute.Node/Services/AssignmentService.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task<NodeControlAssignmentStateResponse> GetStateAsync(
        Guid assignmentId,
        CancellationToken cancellationToken)
    {
        await _mutationGate.WaitAsync(cancellationToken);
        try
        {
            var assignment = await store.ReadAssignmentAsync(
                assignmentId,
                cancellationToken);
            var retained = (await store.ReadSessionsAsync(cancellationToken))
                .Where(value => value.AssignmentId == assignmentId)
                .OrderBy(value => value.SessionId)
                .ToArray();
            if (retained.Length > 1)
            {
                throw new InvalidDataException(
                    "An assignment is bound to multiple retained sessions.");
            }
            if (assignment is not null &&
                retained.Length == 1 &&
                retained[0].SessionId != assignment.SessionId)
            {
                throw new InvalidDataException(
                    "An assignment and its retained session disagree on session identity.");
            }

            var sessionId = assignment?.SessionId ?? retained.SingleOrDefault()?.SessionId;
            if (sessionId is not Guid boundSessionId)
            {
                return new NodeControlAssignmentStateResponse(
                    false,
                    null,
                    null,
                    null,
                    null);
            }

            using var held = await locks.AcquireAsync(
                boundSessionId,
                cancellationToken);
            assignment = await store.ReadAssignmentAsync(
                assignmentId,
                cancellationToken);
            var session = await store.ReadSessionAsync(
                boundSessionId,
                cancellationToken);
            if (session is not null && session.AssignmentId != assignmentId)
            {
                throw new InvalidDataException(
                    "A retained session is bound to a different assignment.");
            }
            if (assignment is null && session?.AssignmentId != assignmentId)
            {
                return new NodeControlAssignmentStateResponse(
                    false,
                    null,
                    null,
                    null,
                    null);
            }

            return new NodeControlAssignmentStateResponse(
                true,
                boundSessionId,
                session?.Status ?? "reserved",
                session?.CurrentAction.Sequence,
                session?.CurrentAction.TranscriptHash);
        }
        finally
        {
            _mutationGate.Release();
        }
    }
```
