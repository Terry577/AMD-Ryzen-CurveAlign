# `tests/CurveAlign.Cloud.Tests/OperationalTopologyValidationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void Version071AcceptsFullCompactDualCcdProfiles(
        string cpuModel,
        int fmaxMhz)
    {
        var request = CompactRequest(cpuModel, fmaxMhz, 12, 2);

        var errors = CalculationRequestValidator.Validate(request);

        Assert.Empty(errors);
    }

    public void Version071RenumbersOneRemainingWholeCcdToCcdZero()
    {
        var request = CompactRequest(
            "AMD Ryzen 7 7840HX 12-Core Processor",
            5125,
            compactCoreCount: 6,
            effectiveCcdCount: 1);

        var errors = CalculationRequestValidator.Validate(request);

        Assert.Empty(errors);
        Assert.All(request.Cpu.Cores, core => Assert.Equal(0, core.CcdId));
        Assert.All(request.Topology, core => Assert.Equal(0, core.CcdIndex));
    }

    public void Version071AllowsDisabledCoresWithinOneNominalCcd()
    {
        var request = CompactRequest(
            "AMD Ryzen 7 9800X3D 8-Core Processor",
            5225,
            compactCoreCount: 6,
            effectiveCcdCount: 1);

        Assert.Empty(CalculationRequestValidator.Validate(request));
    }

    public void Version071RejectsUntrustedAsymmetricDualCcdCounts(
        int compactCoreCount)
    {
        var request = CompactRequest(
            "AMD Ryzen 7 7840HX 12-Core Processor",
            5125,
            compactCoreCount,
            effectiveCcdCount: compactCoreCount > 6 ? 2 : 1);

        var errors = CalculationRequestValidator.Validate(request);

        Assert.Contains("topology", errors.Keys);
    }

    public void Version071RequiresAnExactSupportedProfile()
    {
        var request = CompactRequest(
            "AMD Ryzen Prototype 12-Core Processor",
            5125,
            compactCoreCount: 12,
            effectiveCcdCount: 2);

        var errors = CalculationRequestValidator.Validate(request);

        Assert.Contains("cpu.model", errors.Keys);
    }

    public void Version070KeepsLegacyTopologySemantics()
    {
        var request = CalculationTestData.StartRequest() with
        {
            Cpu = CalculationTestData.StartRequest().Cpu with
            {
                Model = "AMD Ryzen Prototype Processor",
            },
            Hardware = CalculationTestData.StartRequest().Hardware with
            {
                CpuName = "AMD Ryzen Prototype Processor",
            },
        };

        Assert.Empty(CalculationRequestValidator.Validate(request));
    }
```
