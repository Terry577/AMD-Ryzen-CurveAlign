using CurveAlign.Calculation.Engine;

namespace CurveAlign.Cloud.Api.Infrastructure;

/// <summary>
/// Resolves a CPU model against the standard FMax catalog: administrator
/// overrides in the database first, then the embedded engine catalog. The
/// override and embedded catalogs share the engine's model normalization so
/// both key on the same identity.
/// </summary>
public sealed class CpuProfileCatalogProvider(CalculationProtocolRepository repository)
{
    public async Task<StandardFmaxMatch> ResolveAsync(
        string? cpuModel,
        CancellationToken cancellationToken)
    {
        var key = StandardFmaxLookup.NormalizeModel(cpuModel);
        if (key.Length > 0)
        {
            var overrideRow = await repository.GetFmaxOverrideAsync(
                key,
                cancellationToken);
            if (overrideRow is not null)
            {
                return new StandardFmaxMatch(
                    true,
                    overrideRow.DisplayModel,
                    overrideRow.StandardFmaxMhz,
                    overrideRow.CcdCount,
                    overrideRow.CoreCount);
            }
        }
        return StandardFmaxLookup.Resolve(cpuModel);
    }
}
