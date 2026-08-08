# `src/CurveAlign.Calculation.Engine/CpuProfilePolicy.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static string NormalizeCpuModel(string? cpuModel)
    {
        if (string.IsNullOrWhiteSpace(cpuModel))
            return "";
        var normalized = cpuModel.Normalize(NormalizationForm.FormKC)
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("®", "", StringComparison.Ordinal)
            .Replace("™", "", StringComparison.Ordinal);
        normalized = WhitespaceRegex().Replace(normalized.Trim(), " ")
            .ToUpperInvariant();
        if (normalized.StartsWith("AMD ", StringComparison.Ordinal))
            normalized = normalized[4..].TrimStart();
        while (true)
        {
            var undecorated = RadeonGraphicsSuffixRegex().Replace(normalized, "");
            undecorated = CoreProcessorSuffixRegex().Replace(undecorated, "");
            undecorated = ProcessorSuffixRegex().Replace(undecorated, "")
                .TrimEnd();
            if (string.Equals(undecorated, normalized, StringComparison.Ordinal))
                break;
            normalized = undecorated;
        }
        return normalized;
    }

    private static ReadOnlyDictionary<string, CpuProfile> BuildCatalog(
        IEnumerable<CpuProfile> entries)
    {
        var result = new Dictionary<string, CpuProfile>(StringComparer.Ordinal);
        foreach (var profile in entries)
        {
            StandardFmaxPolicy.ValidateFmax(profile.StandardFmaxMhz);
            if (profile.NominalCcdCount is < 1 or > 2 ||
                profile.NominalCoreCount is < 1 or > 256 ||
                profile.NominalCoreCount % profile.NominalCcdCount != 0)
            {
                throw new InvalidOperationException(
                    $"CPU profile {profile.Model} has an invalid nominal topology.");
            }
            result.Add(NormalizeCpuModel(profile.Model), profile);
        }
        return new ReadOnlyDictionary<string, CpuProfile>(result);
    }
```
