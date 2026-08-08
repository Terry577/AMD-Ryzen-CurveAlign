# `src/CurveAlign.Calculation.Engine/RemoteCalculationEngine.Result.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static string? ResultCode(EngineState state)
    {
        var finalAlignment = state.Configurations.SingleOrDefault(
            configuration => string.Equals(
                configuration.Source,
                "final_alignment",
                StringComparison.Ordinal));
        return finalAlignment is not null &&
               finalAlignment.Offsets.Count > 0 &&
               finalAlignment.Offsets.Values.All(offset => offset == 0)
            ? AllZeroAlignmentResultCode
            : null;
    }
```
