# `src/CurveAlign.Cloud.Api/Validation/CalculationRequestValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void ValidateOperationalHardwareMetadata(
        CalculationSessionStartRequest request,
        Dictionary<string, string[]> errors,
        Func<string?, StandardFmaxMatch> resolveProfile)
    {
        var hardware = request.Hardware;
        var calculationProfile = resolveProfile(request.Cpu.Model);
        var hardwareProfile = resolveProfile(hardware.CpuName);
        if (!calculationProfile.Matched ||
            !hardwareProfile.Matched ||
            !string.Equals(
                calculationProfile.ProfileModel,
                hardwareProfile.ProfileModel,
                StringComparison.Ordinal))
        {
            errors["hardware"] =
            [
                "The compact hardware snapshot and signed CPU profile disagree."
            ];
        }
    }
```
