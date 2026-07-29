using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Persistence;

public static class ApplicationConfigurationCompatibility
{
    public static void Validate(
        AppliedConfiguration configuration,
        SystemSnapshot system,
        WindowsTopologySnapshot topology,
        CoreCcdTopology ccdTopology)
    {
        ApplicationConfigStore.Validate(configuration);
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(ccdTopology);
        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(system, topology);
        if (string.IsNullOrWhiteSpace(environmentId) ||
            !string.Equals(
                configuration.EnvironmentId,
                environmentId,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                configuration.CpuManufacturer.Trim(),
                system.CpuVendor.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                configuration.CpuModel.Trim(),
                system.CpuModel.Trim(),
                StringComparison.OrdinalIgnoreCase) ||
            configuration.PhysicalCoreCount != topology.PhysicalCores.Count ||
            configuration.LogicalProcessorCount != topology.LogicalProcessorCount ||
            configuration.CcdCount != ccdTopology.CcdCount ||
            !configuration.CoreToCcd.OrderBy(pair => pair.Key).SequenceEqual(
                ccdTopology.PhysicalCoreToCcd.OrderBy(pair => pair.Key)))
            throw new InvalidDataException(
                "The saved configuration does not match this Windows installation, CPU, or CCD/core topology.");
    }
}
