# `src/CurveAlign.Cloud.Api/Validation/ContributionValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static bool RepresentativeMatches(
        ContributionMeasurement measurement)
    {
        var ordered = measurement.SamplesMicrovolts.Order().ToArray();
        if (ordered.Length == 0 ||
            measurement.RepresentativeMicrovolts < ordered[0] ||
            measurement.RepresentativeMicrovolts > ordered[^1])
        {
            return false;
        }
        var trim = (int)Math.Floor(ordered.Length * 0.10);
        var count = ordered.Length - trim * 2;
        var mean = ordered.Skip(trim).Take(count).Average();
        return Math.Abs(measurement.RepresentativeMicrovolts - mean) <= 1.0;
    }

    private static void ValidateHardware(
        ContributionStartRequest request,
        Dictionary<string, string[]> errors)
    {
        var hardware = request.Hardware;
        if (hardware is null ||
            string.IsNullOrWhiteSpace(hardware.CpuName) ||
            hardware.CpuName.Length > 160 ||
            !string.Equals(
                hardware.CpuName.Trim(),
                request.CpuName.Trim(),
                StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(hardware.CpuArchitecture) ||
            hardware.CpuArchitecture.Length > 64 ||
            hardware.CcdCount != request.CcdCount ||
            hardware.PhysicalCoreCount != request.CoreCount ||
            hardware.LogicalProcessorCount < request.CoreCount ||
            hardware.LogicalProcessorCount > 1024 ||
            hardware.PhysicalCores is null ||
            hardware.ProcessorGroups is null ||
            hardware.NumaNodes is null)
        {
            errors["hardware"] =
                ["Must contain a complete topology matching the contribution."];
            return;
        }

        var topologyInvalid = hardware.PhysicalCores.Count != request.CoreCount;
        TelemetryUploadValidator.ValidateTopology(
            hardware,
            (condition, _, _) => topologyInvalid |= condition,
            (_, _) => topologyInvalid = true);
        if (topologyInvalid)
        {
            errors["hardware"] =
                ["Must contain a complete topology matching the contribution."];
        }
    }

    private static void ValidateRequiredText(
        string? value,
        string field,
        int maximum,
        Dictionary<string, string[]> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum)
            errors[field] = [$"Must contain between 1 and {maximum} characters."];
    }

    private static void ValidateTimestamp(
        DateTimeOffset value,
        string field,
        Dictionary<string, string[]> errors)
    {
        var now = DateTimeOffset.UtcNow;
        if (value < now.AddDays(-30) || value > now.AddMinutes(10))
            errors[field] = ["Must be within the accepted collection window."];
    }
```
