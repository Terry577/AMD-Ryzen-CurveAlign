# `src/CurveAlign.Core/Application/StandardFmaxPolicy.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public static bool TryGetStandardFmaxMhz(
        string? cpuModel,
        out int megahertz)
    {
        var normalized = NormalizeCpuModel(cpuModel);
        megahertz = 0;
        return normalized.Length != 0 && Catalog.TryGetValue(normalized, out megahertz);
    }

    public static int ResolveStartupTarget(
        string? cpuModel,
        int detectedLiveFmaxMhz)
    {
        var detected = Limits.ValidateFmax(detectedLiveFmaxMhz);
        return TryGetStandardFmaxMhz(cpuModel, out var standardFmaxMhz)
            ? standardFmaxMhz
            : detected;
    }

    internal static string NormalizeCpuModel(string? cpuModel)
    {
        if (string.IsNullOrWhiteSpace(cpuModel))
            return "";

        var normalized = cpuModel
            .Normalize(NormalizationForm.FormKC)
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("®", "", StringComparison.Ordinal)
            .Replace("™", "", StringComparison.Ordinal);
        normalized = WhitespaceRegex().Replace(normalized.Trim(), " ")
            .ToUpperInvariant();
        if (normalized.StartsWith("AMD ", StringComparison.Ordinal))
            normalized = normalized[4..].TrimStart();

        // Real SMU/CPUID display names may append both decorations, so remove
        // them repeatedly while leaving the actual SKU text untouched.
        while (true)
        {
            var undecorated = RadeonGraphicsSuffixRegex().Replace(normalized, "");
            undecorated = CoreProcessorSuffixRegex().Replace(undecorated, "");
            undecorated = ProcessorSuffixRegex().Replace(undecorated, "");
            undecorated = undecorated.TrimEnd();
            if (string.Equals(undecorated, normalized, StringComparison.Ordinal))
                break;
            normalized = undecorated;
        }

        return normalized;
    }
```
