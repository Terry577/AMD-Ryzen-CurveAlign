# `src/CurveAlign.Cloud.Api/Infrastructure/CalculationWireContract.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static bool HasTrustedEvidenceDeadline(
        string actionType,
        string actionPayloadJson,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
    {
        var lifetime = expiresAt - issuedAt;
        if (lifetime <= TimeSpan.Zero ||
            lifetime > TimeSpan.FromMilliseconds(
                CalculationActionDeadlinePolicy
                    .MaximumActionLifetimeMilliseconds))
            return false;
        if (actionType is not (
                "measure_voltage_window" or "await_user_decision"))
            return true;
        try
        {
            var decision = JsonSerializer.Deserialize<EngineDecision>(
                actionPayloadJson,
                WebJson);
            return decision is not null &&
                CalculationProtocolCanonicalizer.ActionType(decision) ==
                    actionType &&
                CalculationActionDeadlinePolicy.RequiresEvidence(decision) &&
                CalculationActionDeadlinePolicy.GetEvidenceDeadline(
                    decision,
                    issuedAt) == expiresAt;
        }
        catch (Exception exception) when (
            exception is JsonException or ArgumentException or
                OverflowException)
        {
            return false;
        }
    }
```
