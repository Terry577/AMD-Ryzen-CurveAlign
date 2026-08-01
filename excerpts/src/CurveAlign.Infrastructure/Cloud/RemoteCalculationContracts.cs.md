# `src/CurveAlign.Infrastructure/Cloud/RemoteCalculationContracts.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    internal VerifiedRemoteCalculationAction(
        SignedRemoteCalculationAction envelope,
        RemoteCalculationAction action)
    {
        Envelope = envelope;
        Action = action;
    }
```
