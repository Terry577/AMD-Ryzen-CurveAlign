# `src/CurveAlign.Cloud.Api/Validation/DeviceConfigurationValidator.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private static void ValidateName(
        string? name,
        IDictionary<string, string[]> errors)
    {
        var normalized = name?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            errors["name"] = ["Is required."];
            return;
        }
        if (normalized.Length > 80)
            errors["name"] = ["Cannot exceed 80 characters."];
        else if (normalized.Any(char.IsControl))
            errors["name"] = ["Cannot contain control characters."];
    }

    private static void ValidateText(
        string? value,
        string field,
        int maximumLength,
        IDictionary<string, string[]> errors)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            errors[field] = ["Is required."];
        else if (normalized.Length > maximumLength)
            errors[field] = [$"Cannot exceed {maximumLength} characters."];
        else if (normalized.Any(char.IsControl))
            errors[field] = ["Cannot contain control characters."];
    }

    private static void ValidateTopology(
        IReadOnlyList<ConfigurationCoreTopology>? topology,
        IDictionary<string, string[]> errors)
    {
        if (topology is null || topology.Count is < 1 or > 256)
        {
            errors["topology"] = ["Must contain between 1 and 256 cores."];
            return;
        }

        if (topology.Any(core =>
                core.CoreIndex is < 0 or > 255 ||
                core.CcdIndex is < 0 or > 15 ||
                core.LogicalProcessors is null ||
                core.LogicalProcessors.Count is < 1 or > 4 ||
                core.LogicalProcessors.Any(processor =>
                    processor.Group is < 0 or > 63 ||
                    processor.Index is < 0 or > 63)))
        {
            errors["topology"] =
            [
                "Contains an invalid core, CCD, processor group, or logical " +
                "processor index."
            ];
            return;
        }

        if (topology.Select(core => core.CoreIndex).Distinct().Count() !=
            topology.Count)
        {
            errors["topology"] = ["Core indices must be unique."];
            return;
        }

        var logicalProcessors = topology
            .SelectMany(core => core.LogicalProcessors)
            .Select(processor => (processor.Group, processor.Index))
            .ToArray();
        if (logicalProcessors.Distinct().Count() != logicalProcessors.Length)
        {
            errors["topology"] =
                ["Logical processor mappings must be unique."];
        }
    }

    private static void ValidateOffsets(
        IReadOnlyList<ConfigurationCoreTopology>? topology,
        IReadOnlyList<ConfigurationCoreOffset>? offsets,
        IDictionary<string, string[]> errors)
    {
        if (topology is null || offsets is null ||
            offsets.Count != topology.Count)
        {
            errors["coOffsets"] =
                ["Must contain exactly one offset for every physical core."];
            return;
        }

        if (offsets.Any(offset =>
                offset.CoreIndex is < 0 or > 255 ||
                offset.Offset is < -50 or > 50))
        {
            errors["coOffsets"] =
                ["Core indices or CO offsets are outside the safe range."];
            return;
        }

        var expected = topology.Select(core => core.CoreIndex)
            .OrderBy(value => value);
        var actual = offsets.Select(offset => offset.CoreIndex)
            .OrderBy(value => value);
        if (!expected.SequenceEqual(actual))
        {
            errors["coOffsets"] =
                ["Must map exactly once to every topology core."];
        }
    }
```
