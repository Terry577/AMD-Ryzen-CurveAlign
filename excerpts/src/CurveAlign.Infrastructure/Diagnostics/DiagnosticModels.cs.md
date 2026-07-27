# `src/CurveAlign.Infrastructure/Diagnostics/DiagnosticModels.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static DiagnosticStatus Conclusion(
        IReadOnlyDictionary<string, DiagnosticStatus> checks,
        IReadOnlyCollection<string> criticalChecks)
    {
        if (criticalChecks.Any(name => !checks.ContainsKey(name)))
            return DiagnosticStatus.NotTested;
        var statuses = criticalChecks.Select(name => checks[name]).ToArray();
        if (statuses.Any(status => status == DiagnosticStatus.Fail))
            return DiagnosticStatus.Fail;
        return statuses.All(status => status == DiagnosticStatus.Pass)
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Unverified;
    }
```
