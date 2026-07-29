# `src/CurveAlign.Infrastructure/Cloud/ServerResponseVerifier.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static byte[] BuildCanonical(string purpose, IEnumerable<string?> fields)
    {
        var lines = new List<string>
        {
            "curvealign-response-v1",
            EncodeField(purpose),
        };
        lines.AddRange(fields.Select(EncodeField));
        return Encoding.UTF8.GetBytes(string.Join('\n', lines));
    }
```
