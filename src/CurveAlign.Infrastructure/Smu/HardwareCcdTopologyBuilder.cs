// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Smu;

/// <summary>
/// Groups compact operational CO indexes using the local CPU profile. It
/// deliberately does not inspect fused physical slots or Windows core IDs.
/// </summary>
public static class HardwareCcdTopologyBuilder
{
    public static CoreCcdTopology Create(
        CoreTopology operationalTopology,
        int nominalCcdCount,
        int nominalCoreCount)
    {
        ArgumentNullException.ThrowIfNull(operationalTopology);
        if (nominalCcdCount is < 1 or > 2)
        {
            throw new BackendException(
                "The local CPU profile does not contain a supported CCD count.");
        }
        if (nominalCoreCount < nominalCcdCount || nominalCoreCount > 128)
        {
            throw new BackendException(
                "The local CPU profile does not contain a valid nominal core count.");
        }

        var operationalCoreCount = operationalTopology.PhysicalCoreIds.Count;
        if (nominalCcdCount == 1)
        {
            if (operationalCoreCount > nominalCoreCount)
            {
                throw new BackendException(
                    $"This single-CCD profile contains {nominalCoreCount} nominal cores, " +
                    $"but Arca returned {operationalCoreCount} compact CO offsets.");
            }
            return CoreCcdTopology.ForSingleCcd(operationalTopology);
        }

        if (nominalCoreCount % 2 != 0)
        {
            throw new BackendException(
                "The local dual-CCD CPU profile has an odd nominal core count.");
        }

        if (operationalCoreCount == nominalCoreCount / 2)
        {
            // Treat a disabled complete CCD as one operational CCD and expose
            // its compact offset namespace as CCD0. Its physical die number is
            // intentionally irrelevant to CurveAlign.
            return CoreCcdTopology.ForSingleCcd(operationalTopology);
        }

        if (operationalCoreCount != nominalCoreCount)
        {
            throw new BackendException(
                $"This dual-CCD profile expects either {nominalCoreCount} operational " +
                $"CO offsets or {nominalCoreCount / 2} when one complete CCD is " +
                $"disabled, but Arca returned {operationalCoreCount}. This uncommon " +
                $"asymmetric core layout can be read and written manually, but " +
                $"automatic per-CCD calculation is unavailable.");
        }

        var coresPerCcd = nominalCoreCount / 2;
        return CoreCcdTopology.Create(
            operationalTopology,
            2,
            operationalTopology.PhysicalCoreIds.ToDictionary(
                core => core,
                core => core / coresPerCcd));
    }
}
