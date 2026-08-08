# `src/CurveAlign.Cloud.Api/Infrastructure/ComputeNodeTransport.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static bool IsPermitted(
        IPAddress value,
        TargetKind kind,
        bool allowPrivateControl)
    {
        value = NormalizeMappedAddress(value);
        if (IsGloballyRoutable(value))
            return true;
        return kind == TargetKind.Control &&
            allowPrivateControl &&
            IsPrivateControlAddress(value);
    }
```
