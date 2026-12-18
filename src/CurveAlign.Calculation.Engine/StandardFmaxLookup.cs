// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Calculation.Engine;

/// <summary>Resolves a model using the embedded standard FMax catalog.</summary>
public static class StandardFmaxLookup
{
    public static StandardFmaxMatch Resolve(string? cpuModel) =>
        CpuProfilePolicy.TryResolve(cpuModel, out var profile)
            ? new StandardFmaxMatch(
                true,
                profile.Model,
                profile.StandardFmaxMhz,
                profile.NominalCcdCount,
                profile.NominalCoreCount)
            : new StandardFmaxMatch(false, null, null, null, null);

    public static string Revision => CpuProfilePolicy.Revision;
    public static string TemperatureReference => CpuProfilePolicy.TemperatureReference;
    public static int? TemperatureLimit(string? model) =>
        CpuProfilePolicy.TryResolve(model, out var profile) ? profile.TemperatureLimitCelsius : null;

    public static string NormalizeModel(string? cpuModel) =>
        CpuProfilePolicy.NormalizeCpuModel(cpuModel);

    public static IReadOnlyList<StandardFmaxCatalogEntry> ListCatalog() =>
        CpuProfilePolicy.ListCatalog()
            .Select(profile => new StandardFmaxCatalogEntry(
                NormalizeModel(profile.Model),
                profile.Model,
                profile.StandardFmaxMhz,
                profile.NominalCcdCount,
                profile.NominalCoreCount))
            .ToArray();
}

public sealed record StandardFmaxCatalogEntry(
    string CpuModelKey,
    string Model,
    int StandardFmaxMhz,
    int CcdCount,
    int CoreCount);

public sealed record StandardFmaxMatch(
    bool Matched,
    string? ProfileModel,
    int? FmaxMhz,
    int? CcdCount,
    int? NominalCoreCount);
