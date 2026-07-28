using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Ranking;

public sealed class ManualCoreRankingProvider : ICoreRankingProvider
{
    private readonly IReadOnlyList<RankedCore> _ranking;

    public ManualCoreRankingProvider(CoreTopology topology, IReadOnlyList<int> rankedCoreIds)
    {
        var expected = topology.PhysicalCoreIds.Order().ToArray();
        if (!rankedCoreIds.Order().SequenceEqual(expected))
            throw new ArgumentException("Ranking must contain every physical core exactly once.");
        _ranking = rankedCoreIds.Select((coreId, index) => new RankedCore(
            coreId,
            topology.LogicalIdsFor(coreId),
            index + 1,
            null,
            index == 0,
            index == 1,
            "manual")).ToArray();
    }

    public Task<IReadOnlyList<RankedCore>> GetRankedPhysicalCoresAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_ranking);
    }
}
