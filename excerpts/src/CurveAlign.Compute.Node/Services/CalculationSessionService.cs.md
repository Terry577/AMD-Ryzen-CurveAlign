# `src/CurveAlign.Compute.Node/Services/CalculationSessionService.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static SessionStepRecord CreateStep(SignedCalculationAction action) => new()
    {
        Sequence = action.Sequence,
        ActionType = action.ActionType,
        ActionPayloadJson = action.ActionPayloadJson,
        ActionPayloadSha256 = action.ActionPayloadSha256,
        PreviousTranscriptHash = action.PreviousTranscriptHash,
        TranscriptHash = action.TranscriptHash,
        IssuedAt = action.IssuedAt,
    };

    private static CalculationStepSnapshot ToSnapshot(SessionStepRecord step) => new(
        step.Sequence,
        step.ActionType,
        step.ActionPayloadJson,
        step.ActionPayloadSha256,
        step.PreviousTranscriptHash,
        step.TranscriptHash,
        step.EvidenceType,
        step.EvidencePayloadJson,
        step.EvidencePayloadSha256,
        step.IssuedAt,
        step.CompletedAt);

    private static void CompleteCurrentStep(
        SessionRecord session,
        string evidenceType,
        string evidencePayload,
        string evidenceHash,
        DateTimeOffset completedAt)
    {
        var step = session.Steps.Single(
            value => value.Sequence == session.CurrentAction.Sequence);
        step.EvidenceType = evidenceType;
        step.EvidencePayloadJson = evidencePayload;
        step.EvidencePayloadSha256 = evidenceHash;
        step.CompletedAt = completedAt;
    }

    private static void ValidateBodyHash(string expected, string observed)
    {
        if (!HashEquals(expected, observed))
            throw Conflict("The start request body does not match the reserved payload hash.");
    }

    private CalculationResult? ResultFromSignedAction(
        SignedCalculationAction action)
    {
        if (action.ActionType != "complete")
            return null;

        var decision = JsonSerializer.Deserialize<EngineDecision>(
            action.ActionPayloadJson,
            jsonOptions);
        return decision is CompleteDecision complete
            ? complete.Result
            : throw new InvalidOperationException(
                "A signed complete action does not contain a complete decision.");
    }

    private static DateTimeOffset ActionDeadline(SessionRecord session)
    {
        if (CalculationActionDeadlinePolicy.RequiresEvidence(
                session.CurrentDecision))
        {
            return CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                session.CurrentDecision,
                session.CurrentAction.IssuedAt);
        }
        if (!session.IsTerminal)
        {
            throw new InvalidOperationException(
                "A nonterminal retained session has no evidence deadline.");
        }
        return session.CurrentAction.ExpiresAt;
    }

    private void EnsureCallbackFits(SessionRecord session)
    {
        var callback = session.PendingCallback?.Payload ??
            throw new InvalidOperationException(
                "A calculation transition did not create a callback snapshot.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(callback, jsonOptions);
        if (bytes.Length > _options.MaxCallbackBodyBytes)
        {
            throw new NodeProtocolException(
                StatusCodes.Status422UnprocessableEntity,
                "callback_snapshot_too_large",
                "The cumulative calculation snapshot exceeds the node callback budget; cancel this session and retry with a smaller sampling profile.");
        }
    }
```
