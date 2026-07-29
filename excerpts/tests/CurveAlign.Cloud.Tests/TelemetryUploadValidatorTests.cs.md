# `tests/CurveAlign.Cloud.Tests/TelemetryUploadValidatorTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void ValidUploadHasNoErrors()
    {
        var errors = _validator.Validate(CreateValidRequest());

        Assert.Empty(errors);
    }

    public void BaselineMustUseZeroCo()
    {
        var request = CreateValidRequest();
        request = request with
        {
            Measurements =
            [
                request.Measurements[0] with { CoValue = -5 }
            ]
        };

        var errors = _validator.Validate(request);

        Assert.Contains("measurements[0].coValue", errors.Keys);
    }

    public void RawSamplesOutsideVoltageRangeAreRejected()
    {
        var request = CreateValidRequest();
        request = request with
        {
            Measurements =
            [
                request.Measurements[0] with
                {
                    SamplesMicrovolts = [1_200_000, 50]
                }
            ]
        };

        var errors = _validator.Validate(request);

        Assert.Contains("measurements[0].samplesMicrovolts[1]", errors.Keys);
    }

    public void MeasurementMustReferenceExistingTopology()
    {
        var request = CreateValidRequest();
        request = request with
        {
            Measurements =
            [
                request.Measurements[0] with
                {
                    CcdIndex = 2,
                    CoreIndex = 16
                }
            ]
        };

        var errors = _validator.Validate(request);

        Assert.Contains("measurements[0].ccdIndex", errors.Keys);
        Assert.Contains("measurements[0].coreIndex", errors.Keys);
    }

    public void SimulationUploadIsRejected()
    {
        var request = CreateValidRequest() with { IsRealHardware = false };

        var errors = _validator.Validate(request);

        Assert.Contains("isRealHardware", errors.Keys);
    }

    public void UploadBeforeHardwareRestorationIsRejected()
    {
        var request = CreateValidRequest() with
        {
            RestoredHardwareState = false
        };

        var errors = _validator.Validate(request);

        Assert.Contains("restoredHardwareState", errors.Keys);
    }

    public void MeasurementCcdMustMatchPhysicalCoreTopology()
    {
        var request = CreateValidRequest() with
        {
            Hardware = CreateValidRequest().Hardware with
            {
                CcdCount = 2
            },
            Measurements =
            [
                CreateValidRequest().Measurements[0] with { CcdIndex = 1 },
                CreateValidRequest().Measurements[0] with
                {
                    CcdIndex = 1,
                    Stage = "baseline_zero",
                    SequenceNumber = 1
                }
            ]
        };

        var errors = _validator.Validate(request);

        Assert.Contains("measurements[0].ccdIndex", errors.Keys);
    }
```
