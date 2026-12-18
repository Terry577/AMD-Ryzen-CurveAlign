// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Application;

public static class CoreRankingCompatibility
{
    public static bool IsCompatible(
        IReadOnlyList<int> ranking,
        IReadOnlyList<int> physicalCoreIds,
        string? savedEnvironmentId,
        string? currentEnvironmentId)
    {
        if (ranking.Count == 0)
            return true;
        if (string.IsNullOrWhiteSpace(savedEnvironmentId) ||
            string.IsNullOrWhiteSpace(currentEnvironmentId) ||
            !string.Equals(
                savedEnvironmentId,
                currentEnvironmentId,
                StringComparison.Ordinal))
            return false;
        return ranking.Count == physicalCoreIds.Count &&
               ranking.Distinct().Count() == ranking.Count &&
               ranking.Order().SequenceEqual(physicalCoreIds.Order());
    }
}
