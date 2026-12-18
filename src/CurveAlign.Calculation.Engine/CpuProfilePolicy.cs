// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;

namespace CurveAlign.Calculation.Engine;

internal static partial class CpuProfilePolicy
{
    private sealed record EmbeddedCatalog(string Revision, string TemperatureReference, CpuProfile[] Profiles);
    private static readonly EmbeddedCatalog Source = Load();
    private static readonly ReadOnlyDictionary<string, CpuProfile> Catalog = BuildCatalog(Source.Profiles);

    internal static string Revision => Source.Revision;
    internal static string TemperatureReference => Source.TemperatureReference;

    private static EmbeddedCatalog Load()
    {
        using var input = typeof(CpuProfilePolicy).Assembly.GetManifestResourceStream("CurveAlign.CpuProfiles.v1.json")
            ?? throw new InvalidDataException("The embedded CPU catalog is missing.");
        var catalog = System.Text.Json.JsonSerializer.Deserialize<EmbeddedCatalog>(input);
        if (catalog?.Profiles is not { Length: > 0 } || string.IsNullOrWhiteSpace(catalog.Revision) ||
            string.IsNullOrWhiteSpace(catalog.TemperatureReference) ||
            catalog.Profiles.Any(p => string.IsNullOrWhiteSpace(p.Model) || p.TemperatureLimitCelsius is < 40 or > 125))
            throw new InvalidDataException("Invalid CPU catalog.");
        return catalog;
    }

    public static bool TryResolve(string? cpuModel, out CpuProfile profile) =>
        Catalog.TryGetValue(NormalizeCpuModel(cpuModel), out profile!);

    // Model keys are normalized before comparison.
    public static IReadOnlyList<CpuProfile> ListCatalog() =>
        Catalog.Values
            .OrderBy(
                profile => NormalizeCpuModel(profile.Model),
                StringComparer.Ordinal)
            .ToArray();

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

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\s+(?:WITH|W/)\s+RADEON(?:\s+(?:TM\s+)?)?GRAPHICS\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex RadeonGraphicsSuffixRegex();

    [GeneratedRegex(@"\s+\d+\s*-\s*CORE\s+PROCESSOR\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex CoreProcessorSuffixRegex();

    [GeneratedRegex(@"\s+PROCESSOR\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessorSuffixRegex();
}

internal sealed record CpuProfile(
    string Model,
    int StandardFmaxMhz,
    int NominalCcdCount,
    int NominalCoreCount,
    int? TemperatureLimitCelsius);
