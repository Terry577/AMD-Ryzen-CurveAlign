namespace CurveAlign.Calculation.Engine;

/// <summary>
/// Server-side facade for resolving a CPU model against the private standard
/// FMax catalog. The catalog remains in the calculation-engine assembly and is
/// never returned to clients as a whole.
/// </summary>
public static class StandardFmaxLookup
{
    public static StandardFmaxMatch Resolve(string? cpuModel) =>
        StandardFmaxPolicy.TryResolve(cpuModel, out var fmaxMhz)
            ? new StandardFmaxMatch(true, fmaxMhz)
            : new StandardFmaxMatch(false, null);
}

public sealed record StandardFmaxMatch(bool Matched, int? FmaxMhz);
