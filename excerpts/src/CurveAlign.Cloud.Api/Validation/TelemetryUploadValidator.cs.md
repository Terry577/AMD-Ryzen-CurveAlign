# `src/CurveAlign.Cloud.Api/Validation/TelemetryUploadValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static double CalculateTrimmedMean(
        IReadOnlyList<int> samples)
    {
        var ordered = samples.Order().ToArray();
        var trimCount = (int)Math.Floor(ordered.Length * 0.10);
        return ordered
            .Skip(trimCount)
            .Take(ordered.Length - trimCount * 2)
            .Average();
    }
```
