using CurveAlign.Calculation.Engine;

namespace CurveAlign.Calculation.Engine.Tests;

public sealed class StandardFmaxLookupTests
{
    [Theory]
    [InlineData("Ryzen 7 9800X3D", 5225, 1, 8)]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", 5225, 1, 8)]
    [InlineData("AMD Ryzen 9 9950X3D 16-Core Processor", 5725, 2, 16)]
    [InlineData("AMD Ryzen 9 7945HX with Radeon Graphics", 5425, 2, 16)]
    [InlineData("AMD Ryzen 9 9850HX 12-Core Processor", 5225, 2, 12)]
    [InlineData("AMD Ryzen 7 7840HX 12-Core Processor", 5125, 2, 12)]
    public void KnownCpuModelsReturnCatalogValue(
        string cpuModel,
        int expectedFmaxMhz,
        int expectedCcdCount,
        int expectedCoreCount)
    {
        var result = StandardFmaxLookup.Resolve(cpuModel);

        Assert.True(result.Matched);
        Assert.Equal(expectedFmaxMhz, result.FmaxMhz);
        Assert.Equal(expectedCcdCount, result.CcdCount);
        Assert.Equal(expectedCoreCount, result.NominalCoreCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("AMD Ryzen Prototype Processor")]
    [InlineData("AMD Ryzen 7 7840HX Engineering Sample Processor")]
    [InlineData("Intel Core i9")]
    public void UnknownCpuModelsAreExplicitlyUnmatched(string cpuModel)
    {
        var result = StandardFmaxLookup.Resolve(cpuModel);

        Assert.False(result.Matched);
        Assert.Null(result.FmaxMhz);
        Assert.Null(result.CcdCount);
        Assert.Null(result.NominalCoreCount);
    }
}
