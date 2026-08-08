# `src/CurveAlign.Cloud.Api/Infrastructure/ComputeNodeRepository.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private string? UnprotectAssignment(string protectedValue)
    {
        try { return _assignmentProtector.Unprotect(protectedValue); }
        catch (CryptographicException) { return null; }
    }
```
