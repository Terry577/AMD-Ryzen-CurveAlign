// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Persistence;

public static class ApplicationConfigurationCompatibility
{
    public static void ValidateForBoot(
        AppliedConfiguration configuration,
        CpuInfo cpu,
        IEnumerable<int> liveOperationalCoreIds)
    {
        ApplicationConfigStore.Validate(configuration);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(liveOperationalCoreIds);
        var liveIds = liveOperationalCoreIds.Order().ToArray();
        if (!liveIds.SequenceEqual(Enumerable.Range(0, liveIds.Length)) ||
            !string.Equals(
                configuration.CpuManufacturer.Trim(),
                cpu.Manufacturer.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                configuration.CpuModel.Trim(),
                cpu.Model.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            configuration.PhysicalCoreCount != liveIds.Length ||
            !configuration.Offsets.Keys.Order().SequenceEqual(liveIds))
        {
            throw new InvalidDataException(
                "The local startup configuration does not match this CPU or its " +
                "current compact operational CO layout.");
        }
    }

    public static void Validate(
        AppliedConfiguration configuration,
        SystemSnapshot system,
        CpuInfo cpu,
        CoreCcdTopology ccdTopology)
    {
        ApplicationConfigStore.Validate(configuration);
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            system,
            cpu,
            ccdTopology);
        if (string.IsNullOrWhiteSpace(environmentId) ||
            !string.Equals(
                configuration.EnvironmentId,
                environmentId,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                configuration.CpuManufacturer.Trim(),
                cpu.Manufacturer.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                configuration.CpuModel.Trim(),
                cpu.Model.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            configuration.PhysicalCoreCount != cpu.PhysicalCoreCount ||
            configuration.CcdCount != ccdTopology.CcdCount ||
            !configuration.CoreToCcd.OrderBy(pair => pair.Key).SequenceEqual(
                ccdTopology.PhysicalCoreToCcd.OrderBy(pair => pair.Key)))
            throw new InvalidDataException(
                "The saved configuration does not match this installation or " +
                "the SMU-reported CPU/CCD topology.");
    }
}
