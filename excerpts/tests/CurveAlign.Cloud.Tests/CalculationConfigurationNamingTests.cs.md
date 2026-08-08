# `tests/CurveAlign.Cloud.Tests/CalculationConfigurationNamingTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void VoltageLimitNameConvertsMicrovoltsToVolts()
    {
        var configuration = Configuration(
            "voltage_limit",
            new Dictionary<int, long> { [0] = 1_200_000 });

        Assert.Equal(
            "Voltage limit · CCD0 1.2000 V",
            CalculationEndpoints.ConfigurationName(configuration));
    }

    public void FinalAlignmentNameIncludesEveryCcdTargetInStableOrder()
    {
        var configuration = Configuration(
            "final_alignment",
            new Dictionary<int, long>
            {
                [1] = 1_199_500,
                [0] = 1_212_750,
            });

        Assert.Equal(
            "Final alignment · CCD0 1.2128 V/CCD1 1.1995 V",
            CalculationEndpoints.ConfigurationName(configuration));
    }

    public void FinalAlignmentWithoutTargetsRetainsTheLegacyName()
    {
        var configuration = Configuration(
            "final_alignment",
            new Dictionary<int, long>());

        Assert.Equal(
            "Final alignment",
            CalculationEndpoints.ConfigurationName(configuration));
    }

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
