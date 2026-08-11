# `tests/CurveAlign.Cloud.Tests/CalculationConfigurationNamingTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void InvalidAllZeroResultIsNeverPersistedAsActiveConfiguration()
    {
        var valid = Result(resultCode: null);
        var invalid = Result(
            RemoteCalculationEngine.AllZeroAlignmentResultCode);

        Assert.True(CalculationEndpoints.ShouldPersistCompletedConfigurations(
            valid,
            isRealHardware: true));
        Assert.False(CalculationEndpoints.ShouldPersistCompletedConfigurations(
            invalid,
            isRealHardware: true));
        Assert.False(CalculationEndpoints.ShouldPersistCompletedConfigurations(
            valid,
            isRealHardware: false));
    }
```
