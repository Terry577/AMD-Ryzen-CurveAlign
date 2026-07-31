# `src/CurveAlign.Cloud.Api/Validation/BlockingDiagnosticEventValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void ValidateEnvironment(
        DiagnosticEnvironmentSnapshot? environment,
        Action<string, string> add,
        Action<bool, string, string> addIf)
    {
        if (environment is null)
        {
            add("environment", "Is required.");
            return;
        }

        addIf(
            string.IsNullOrWhiteSpace(environment.OperatingSystem) ||
            environment.OperatingSystem.Length > 80,
            "environment.operatingSystem",
            "Must contain between 1 and 80 characters.");
        addIf(
            environment.CpuName?.Length > 160,
            "environment.cpuName",
            "Cannot exceed 160 characters.");
        addIf(
            environment.PhysicalCoreCount is < 1 or > 256,
            "environment.physicalCoreCount",
            "Must be between 1 and 256 when provided.");
        addIf(
            environment.LogicalProcessorCount is < 1 or > 1024,
            "environment.logicalProcessorCount",
            "Must be between 1 and 1024 when provided.");
        addIf(
            environment.ReportedCcdCount is < 0 or > 16,
            "environment.reportedCcdCount",
            "Must be between 0 and 16 when provided.");
        addIf(
            environment.Command is not null &&
            !AllowedCommands.Contains(environment.Command),
            "environment.command",
            "Is not an allowed read-only diagnostic command.");
        addIf(
            environment.ExitCode is < -1 or > 255,
            "environment.exitCode",
            "Must be between -1 and 255 when provided.");
        addIf(
            environment.ElapsedMilliseconds is < 0 or > 300_000,
            "environment.elapsedMilliseconds",
            "Must be between 0 and 300000 when provided.");
    }
```
