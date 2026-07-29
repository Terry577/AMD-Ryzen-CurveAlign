# `tests/CurveAlign.Cloud.Tests/UploadApiIntegrationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void PublicUploadDefaultsHaveBoundedLimits()
    {
        var options = new CloudOptions();

        Assert.Equal(32 * 1024 * 1024, options.MaxRequestBodyBytes);
        Assert.Equal(
            64 * 1024 * 1024,
            options.MaxDecompressedRequestBodyBytes);
        Assert.InRange(options.UploadRequestsPerMinutePerIp, 1, 10);
        Assert.Equal(10_000, options.MaxMeasurementsPerUpload);
        Assert.Equal(30_000, options.MaxSamplesPerMeasurement);
    }
```
