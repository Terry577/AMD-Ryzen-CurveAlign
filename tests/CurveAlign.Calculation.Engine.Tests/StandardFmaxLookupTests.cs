using CurveAlign.Calculation.Engine;

namespace CurveAlign.Calculation.Engine.Tests;

public sealed class StandardFmaxLookupTests
{
    [Theory]
    [InlineData("Ryzen 7 9800X3D", 5225)]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", 5225)]
    [InlineData("AMD Ryzen 9 9950X3D 16-Core Processor", 5725)]
    [InlineData("AMD Ryzen 9 7945HX with Radeon Graphics", 5425)]
    public void KnownCpuModelsReturnCatalogValue(
        string cpuModel,
        int expectedFmaxMhz)
    {
        var result = StandardFmaxLookup.Resolve(cpuModel);

        Assert.True(result.Matched);
        Assert.Equal(expectedFmaxMhz, result.FmaxMhz);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AMD Ryzen Prototype Processor")]
    [InlineData("Intel Core i9")]
    public void UnknownCpuModelsAreExplicitlyUnmatched(string cpuModel)
    {
        var result = StandardFmaxLookup.Resolve(cpuModel);

        Assert.False(result.Matched);
        Assert.Null(result.FmaxMhz);
    }
}
