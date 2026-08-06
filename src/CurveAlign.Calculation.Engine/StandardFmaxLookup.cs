namespace CurveAlign.Calculation.Engine;

/// <summary>
/// Server-side facade for resolving a CPU model against the private standard
/// FMax catalog. The catalog remains in the calculation-engine assembly and is
/// never returned to clients as a whole.
/// </summary>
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

    // Shared normalization so database overrides key on exactly the same
    // model identity as the embedded catalog.
    public static string NormalizeModel(string? cpuModel) =>
        CpuProfilePolicy.NormalizeCpuModel(cpuModel);

    // Read-only catalog enumeration for server-side administration tooling.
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
