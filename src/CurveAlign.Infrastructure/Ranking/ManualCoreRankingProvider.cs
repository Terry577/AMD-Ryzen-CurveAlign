using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Ranking;

public sealed class ManualCoreRankingProvider : ICoreRankingProvider
{
    private readonly IReadOnlyList<RankedCore> _ranking;

    public ManualCoreRankingProvider(
        CoreTopology topology,
        IReadOnlyList<int> rankedCoreIds,
        CoreCcdTopology? ccdTopology = null)
    {
        var expected = topology.PhysicalCoreIds.Order().ToArray();
        if (!rankedCoreIds.Order().SequenceEqual(expected))
            throw new ArgumentException("Ranking must contain every physical core exactly once.");
        ccdTopology ??= CoreCcdTopology.ForSingleCcd(topology);
        if (!ccdTopology.PhysicalCoreToCcd.Keys.Order().SequenceEqual(expected))
            throw new ArgumentException("CCD topology does not match the core topology.");
        var rankings = new List<RankedCore>(rankedCoreIds.Count);
        foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
        {
            var ccdRanking = rankedCoreIds
                .Where(core => ccdTopology.CcdFor(core) == ccdId)
                .ToArray();
            rankings.AddRange(ccdRanking.Select((coreId, index) => new RankedCore(
                coreId,
                topology.LogicalIdsFor(coreId),
                index + 1,
                null,
                ccdId == 0 && index == 0,
                ccdId == 0 && index == 1,
                "manual")
            {
                CcdId = ccdId,
            }));
        }
        _ranking = rankings;
    }

    public Task<IReadOnlyList<RankedCore>> GetRankedPhysicalCoresAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_ranking);
    }
}
