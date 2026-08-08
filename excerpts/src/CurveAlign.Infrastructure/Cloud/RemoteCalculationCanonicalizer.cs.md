# `src/CurveAlign.Infrastructure/Cloud/RemoteCalculationCanonicalizer.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static byte[] SerializeStartRequest(
        RemoteCalculationSessionStartRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JsonSerializer.SerializeToUtf8Bytes(request, CloudJson.Options);
    }

    public static byte[] ResolveExactStartPayload(
        RemoteCalculationSessionStartRequest request)
    {
        var canonical = SerializeStartRequest(request);
        if (request.ExactPayloadUtf8.IsEmpty)
            return canonical;
        var exact = request.ExactPayloadUtf8.ToArray();
        if (!canonical.AsSpan().SequenceEqual(exact))
        {
            CryptographicOperations.ZeroMemory(exact);
            throw new InvalidDataException(
                "The resumed calculation start payload is not byte-exact.");
        }
        return exact;
    }

    public static string NextTranscriptHash(
        string previousHash,
        long sequence,
        string actionType,
        string actionPayloadSha256)
    {
        EnsureSha256(previousHash, nameof(previousHash));
        EnsureSha256(actionPayloadSha256, nameof(actionPayloadSha256));
        return Sha256(string.Join(
            '\n',
            "curvealign-calculation-transcript-v2",
            previousHash.ToLowerInvariant(),
            sequence.ToString(CultureInfo.InvariantCulture),
            actionType,
            actionPayloadSha256.ToLowerInvariant()));
    }

    public static string AfterEvidence(
        string actionTranscriptHash,
        string evidencePayloadSha256)
    {
        EnsureSha256(actionTranscriptHash, nameof(actionTranscriptHash));
        EnsureSha256(evidencePayloadSha256, nameof(evidencePayloadSha256));
        return Sha256(string.Join(
            '\n',
            "curvealign-calculation-evidence-v2",
            actionTranscriptHash.ToLowerInvariant(),
            evidencePayloadSha256.ToLowerInvariant()));
    }
```
