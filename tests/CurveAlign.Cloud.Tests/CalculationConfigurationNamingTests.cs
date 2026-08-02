using CurveAlign.Calculation.Engine;
using CurveAlign.Cloud.Api.Endpoints;

namespace CurveAlign.Cloud.Tests;

public sealed class CalculationConfigurationNamingTests
{
    [Fact]
    public void VoltageLimitNameConvertsMicrovoltsToVolts()
    {
        var configuration = Configuration(
            "voltage_limit",
            new Dictionary<int, long> { [0] = 1_200_000 });

        Assert.Equal(
            "Voltage limit · CCD0 1.2000 V",
            CalculationEndpoints.ConfigurationName(configuration));
    }

    [Fact]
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

    [Fact]
    public void FinalAlignmentWithoutTargetsRetainsTheLegacyName()
    {
        var configuration = Configuration(
            "final_alignment",
            new Dictionary<int, long>());

        Assert.Equal(
            "Final alignment",
            CalculationEndpoints.ConfigurationName(configuration));
    }

    private static CalculatedConfiguration Configuration(
        string source,
        IReadOnlyDictionary<int, long> targets) =>
        new(
            "test",
            source,
            new Dictionary<int, int> { [0] = -10 },
            5_225,
            targets);
}
