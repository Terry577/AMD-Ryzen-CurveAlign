# `src/CurveAlign.Cloud.Api/Security/SiliconQualityCurveProtocol.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string ComputePayloadSha256(
        SiliconQualityCurveSeries? best,
        SiliconQualityCurveSeries? worst,
        SiliconQualityCurveSeries? current)
    {
        var canonical = string.Join('\n',
            PayloadDomain,
            CurveField("best", best),
            CurveField("worst", worst),
            CurveField("current", current));
        return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }
```
