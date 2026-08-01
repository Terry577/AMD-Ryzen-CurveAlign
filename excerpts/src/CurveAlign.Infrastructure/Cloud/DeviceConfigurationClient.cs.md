# `src/CurveAlign.Infrastructure/Cloud/DeviceConfigurationClient.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void EnsureSucceeded(bool succeeded, string? reason)
    {
        if (!succeeded)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(reason)
                    ? "The configuration operation was rejected."
                    : reason.Trim());
        }
    }
```
