# `tests/CurveAlign.Tests/StandardFmaxPolicyTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void CatalogContainsEveryExplicitCpuModel(
        string model,
        int expectedMhz)
    {
        Assert.True(StandardFmaxPolicy.TryGetStandardFmaxMhz(
            model,
            out var actualMhz));
        Assert.Equal(expectedMhz, actualMhz);
    }

    public void CatalogAcceptsOnlyKnownDisplayNameDecoration(
        string model,
        int expectedMhz)
    {
        Assert.True(StandardFmaxPolicy.TryGetStandardFmaxMhz(
            model,
            out var actualMhz));
        Assert.Equal(expectedMhz, actualMhz);
    }

    public void UnknownCpuKeepsThePreRunValueAsItsRestoreTarget()
    {
        var decision = StandardFmaxPolicy.ResolveRestoreTarget(
            "AMD Ryzen 7 8845HS with Radeon Graphics",
            5125);

        Assert.Equal(5125, decision.PreRunFmaxMhz);
        Assert.Equal(5125, decision.RestoreTargetFmaxMhz);
        Assert.Null(decision.StandardFmaxMhz);
        Assert.Equal(StandardFmaxPolicy.PreRunLiveSource, decision.Source);
    }
```
