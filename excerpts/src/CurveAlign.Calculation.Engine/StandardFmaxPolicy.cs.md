# `src/CurveAlign.Calculation.Engine/StandardFmaxPolicy.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static int ValidateFmax(int megahertz)
    {
        if (megahertz is < MinimumSupportedFmaxMhz or
            > MaximumSupportedFmaxMhz ||
            megahertz % 25 != 0)
            throw new ArgumentOutOfRangeException(nameof(megahertz));
        return megahertz;
    }

    private static ReadOnlyDictionary<string, int> BuildCatalog(
        IEnumerable<(string Model, int Megahertz)> entries)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (model, megahertz) in entries)
            result.Add(NormalizeCpuModel(model), ValidateFmax(megahertz));
        return new ReadOnlyDictionary<string, int>(result);
    }

    private static string NormalizeCpuModel(string? cpuModel)
    {
        if (string.IsNullOrWhiteSpace(cpuModel))
            return "";
        var normalized = cpuModel.Normalize(NormalizationForm.FormKC)
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("®", "", StringComparison.Ordinal)
            .Replace("™", "", StringComparison.Ordinal);
        normalized = WhitespaceRegex().Replace(normalized.Trim(), " ").ToUpperInvariant();
        if (normalized.StartsWith("AMD ", StringComparison.Ordinal))
            normalized = normalized[4..].TrimStart();
        while (true)
        {
            var undecorated = RadeonGraphicsSuffixRegex().Replace(normalized, "");
            undecorated = CoreProcessorSuffixRegex().Replace(undecorated, "");
            undecorated = ProcessorSuffixRegex().Replace(undecorated, "").TrimEnd();
            if (string.Equals(undecorated, normalized, StringComparison.Ordinal))
                break;
            normalized = undecorated;
        }
        return normalized;
    }
```
