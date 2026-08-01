# `src/CurveAlign.Cloud.Api/Infrastructure/DeviceConfigurationCanonicalizer.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string ComputeResponsePayloadHash(
        string operation,
        IEnumerable<DeviceConfiguration> configurations,
        Guid? targetConfigurationId = null,
        bool deleted = false)
    {
        var records = configurations.ToArray();
        return HashFields(
            "curvealign-device-configuration-response-v1",
            [
                operation,
                targetConfigurationId?.ToString("N"),
                deleted ? "1" : "0",
                records.Length.ToString(CultureInfo.InvariantCulture),
                .. records.Select(ComputeRecordHash),
            ]);
    }
```
