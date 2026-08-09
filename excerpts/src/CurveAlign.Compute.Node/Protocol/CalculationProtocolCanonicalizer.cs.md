# `src/CurveAlign.Compute.Node/Protocol/CalculationProtocolCanonicalizer.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string ActionType(EngineDecision decision) => decision switch
    {
        MeasureVoltageWindowDecision => "measure_voltage_window",
        AwaitUserDecisionDecision => "await_user_decision",
        CompleteDecision => "complete",
        AbortDecision => "abort",
        _ => throw new ArgumentOutOfRangeException(nameof(decision)),
    };

    public static string EvidenceType(CalculationEvidence evidence) => evidence switch
    {
        VoltageWindowEvidence => "voltage_window",
        UserDecisionEvidence => "user_decision",
        _ => throw new ArgumentOutOfRangeException(nameof(evidence)),
    };

    public static string Sha256(string value) =>
        Sha256(Encoding.UTF8.GetBytes(value));

    public static string Sha256(ReadOnlySpan<byte> value) =>
        Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();

    public static string CanonicalizeStrictJson(JsonElement value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
            WriteCanonicalJson(writer, value);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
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
