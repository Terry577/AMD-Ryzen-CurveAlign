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
}

public sealed record StandardFmaxMatch(
    bool Matched,
    string? ProfileModel,
    int? FmaxMhz,
    int? CcdCount,
    int? NominalCoreCount);
