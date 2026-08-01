# `tests/CurveAlign.Cloud.Tests/DeviceConfigurationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void CompletedConfigurationValidationRequiresExactTopology()
    {
        var valid = CreateCompleted(new string('a', 64), "first");

        Assert.Empty(DeviceConfigurationValidator.ValidateCompleted(valid));

        var invalid = valid with
        {
            LogicalProcessorCount = 3,
            CoOffsets = [new ConfigurationCoreOffset(0, -5)]
        };
        var errors = DeviceConfigurationValidator.ValidateCompleted(invalid);
        Assert.Contains("logicalProcessorCount", errors.Keys);
        Assert.Contains("coOffsets", errors.Keys);
    }
```
