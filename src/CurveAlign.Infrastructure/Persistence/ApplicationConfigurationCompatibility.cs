using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Persistence;

public static class ApplicationConfigurationCompatibility
{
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
            configuration.LogicalProcessorCount != cpu.LogicalProcessorCount ||
            configuration.CcdCount != ccdTopology.CcdCount ||
            !configuration.CoreToCcd.OrderBy(pair => pair.Key).SequenceEqual(
                ccdTopology.PhysicalCoreToCcd.OrderBy(pair => pair.Key)))
            throw new InvalidDataException(
                "The saved configuration does not match this installation or " +
                "the SMU-reported CPU/CCD topology.");
    }
}
