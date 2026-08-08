# `src/CurveAlign.Cloud.Api/Infrastructure/CalculationSessionRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task<StoredCalculationAction> ReplayTerminalEvidenceAsync(
        StoredComputeAssignment assignment,
        long sequence,
        string actionTranscriptHash,
        string evidencePayloadSha256,
        CalculationEvidence evidence,
        CancellationToken cancellationToken)
    {
        var payload = CalculationProtocolCanonicalizer.SerializeEvidence(
            evidence,
            _nodeJsonOptions);
        if (!string.Equals(
                CalculationProtocolCanonicalizer.Sha256(payload),
                evidencePayloadSha256,
                StringComparison.OrdinalIgnoreCase))
            throw new CalculationSessionConflictException(
                "The terminal replay evidence payload hash is invalid.");
        return await ReplayTerminalTransitionAsync(
            assignment,
            sequence,
            actionTranscriptHash,
            CalculationProtocolCanonicalizer.EvidenceType(evidence),
            evidencePayloadSha256,
            cancellationToken);
    }

    public async Task<StoredCalculationAction> ReplayTerminalCancelAsync(
        StoredComputeAssignment assignment,
        long sequence,
        string actionTranscriptHash,
        string reasonCode,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new { reasonCode }, jsonOptions);
        return await ReplayTerminalTransitionAsync(
            assignment,
            sequence,
            actionTranscriptHash,
            "cancel",
            CalculationProtocolCanonicalizer.Sha256(payload),
            cancellationToken);
    }
```
