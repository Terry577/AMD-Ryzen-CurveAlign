# `tests/CurveAlign.Cloud.Tests/CalculationProtocolTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void DuplicateEngineCoreIdsProduceValidationErrorInsteadOfException()
    {
        var request = CalculationTestData.StartRequest();
        request = request with
        {
            Cpu = request.Cpu with
            {
                Cores =
                [
                    request.Cpu.Cores[0],
                    request.Cpu.Cores[1] with { PhysicalCoreId = 0 },
                ],
            },
        };

        var errors = CalculationRequestValidator.Validate(request);

        Assert.Contains("topology", errors.Keys);
    }

    public void CalculationApiRejectsUnsafeOrUnalignedFmaxValues(int fmaxMhz)
    {
        var template = CalculationTestData.StartRequest();
        var request = template with
        {
            InitialHardware = template.InitialHardware with
            {
                FmaxMhz = fmaxMhz,
            },
        };

        Assert.Contains(
            "initialHardware.fmaxMhz",
            CalculationRequestValidator.Validate(request).Keys);
    }

    public void MalformedCalculationMetadataIsRejectedBeforePersistence()
    {
        var request = CalculationTestData.StartRequest();
        var oversizedModel = new string('x', 161);
        var oversized = request with
        {
            Cpu = request.Cpu with { Model = oversizedModel },
            Hardware = request.Hardware with { CpuName = oversizedModel },
        };
        var nullTopologyEntry = request with
        {
            Topology = [null!, request.Topology[1]],
        };

        Assert.Contains(
            "hardware",
            CalculationRequestValidator.Validate(oversized).Keys);
        Assert.Contains(
            "topology",
            CalculationRequestValidator.Validate(nullTopologyEntry).Keys);
    }
```
