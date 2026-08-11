# `tests/CurveAlign.Cloud.Tests/SiliconQualityCurveTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void AssertCurve(
        SiliconQualityCurveSeries? curve,
        int baseMicrovolts,
        int standardFmaxMhz = StandardFmaxMhz)
    {
        Assert.NotNull(curve);
        Assert.Equal(17, curve.Points.Count);
        Assert.Equal(ExpectedFmaxValues(standardFmaxMhz), curve.Points.Select(
            point => point.FmaxMhz));
        Assert.Equal(baseMicrovolts, curve.Points[0].RepresentativeMicrovolts);
        Assert.Equal(
            baseMicrovolts + 16 * 100,
            curve.Points[^1].RepresentativeMicrovolts);
    }
```
