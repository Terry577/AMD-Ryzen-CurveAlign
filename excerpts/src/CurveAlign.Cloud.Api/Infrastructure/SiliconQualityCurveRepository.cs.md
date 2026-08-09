# `src/CurveAlign.Cloud.Api/Infrastructure/SiliconQualityCurveRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static ResultCheckpointPresence CheckpointPresence(
        string resultJson)
    {
        try
        {
            using var document = JsonDocument.Parse(resultJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return ResultCheckpointPresence.Invalid;
            if (!document.RootElement.TryGetProperty(
                    "contributionCheckpoints",
                    out var checkpoints) ||
                checkpoints.ValueKind == JsonValueKind.Null)
            {
                return ResultCheckpointPresence.Missing;
            }
            if (checkpoints.ValueKind != JsonValueKind.Array)
                return ResultCheckpointPresence.Invalid;
            return checkpoints.GetArrayLength() == 0
                ? ResultCheckpointPresence.Missing
                : ResultCheckpointPresence.Present;
        }
        catch (JsonException)
        {
            return ResultCheckpointPresence.Invalid;
        }
    }

    private Candidate? TryCreateCandidate(
        CandidateRow row,
        string expectedCpuModelKey,
        int standardFmaxMhz,
        int expectedCcdCount,
        int expectedCoreCount,
        IReadOnlyList<int> expectedFmaxValues)
    {
        try
        {
            var request = JsonSerializer.Deserialize<CalculationStartRequest>(
                row.EngineRequestJson,
                jsonOptions);
            var hardware = JsonSerializer.Deserialize<HardwareSnapshot>(
                row.HardwareJson,
                jsonOptions);
            var result = JsonSerializer.Deserialize<CalculationResult>(
                row.ResultJson,
                jsonOptions);
            if (request?.Cpu is null || request.InitialHardware is null ||
                request.Settings is null ||
                hardware is null || result is null ||
                !MatchesIdentity(
                    row,
                    request,
                    hardware,
                    result,
                    expectedCpuModelKey,
                    standardFmaxMhz,
                    expectedCcdCount,
                    expectedCoreCount) ||
                !TryCreateCoreCcdMap(
                    request.Cpu,
                    hardware,
                    expectedCcdCount,
                    expectedCoreCount,
                    out var coreCcdMap))
            {
                return null;
            }

            if (request.ContributionFmaxSweepMhz is { } requestedSweep &&
                !requestedSweep.SequenceEqual(expectedFmaxValues))
            {
                return null;
            }

            if (result.ContributionCheckpoints is { Count: > 0 })
            {
                return TryBuildCurveFromResult(
                    row,
                    result.ContributionCheckpoints,
                    coreCcdMap,
                    expectedFmaxValues,
                    expectedCcdCount,
                    expectedCoreCount);
            }
            return TryBuildCurveFromEvidence(
                row,
                request,
                coreCcdMap,
                expectedFmaxValues,
                expectedCcdCount,
                expectedCoreCount);
        }
        catch (Exception exception) when (exception is
            JsonException or InvalidOperationException or OverflowException)
        {
            // Historical rows and manually altered JSON are untrusted input.
            return null;
        }
    }

    private sealed class ResearchPointBuilder(
        Guid id,
        int fmaxMhz,
        string phase,
        int requestedOffsetDelta,
        string coOffsetsJson,
        string payloadSha256,
        int measurementCount,
        long sampleCount)
    {
        public List<ResearchMeasurementRow> Measurements { get; } = [];

        public ResearchPointRow ToRow() => new(
            id,
            fmaxMhz,
            phase,
            requestedOffsetDelta,
            coOffsetsJson,
            payloadSha256,
            measurementCount,
            sampleCount,
            Measurements);
    }
```
