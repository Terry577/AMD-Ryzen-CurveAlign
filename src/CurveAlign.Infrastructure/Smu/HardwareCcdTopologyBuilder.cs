using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Smu;

public static class HardwareCcdTopologyBuilder
{
    public static CoreCcdTopology Create(
        CoreTopology coreTopology,
        HardwareTopologyDetails hardware,
        SmuTopologyValidation? validation)
    {
        if (hardware.CcdCount is < 1 or > 2)
            throw new BackendException("Hardware information does not contain a supported CCD count.");
        if (hardware.PhysicalCoreCount != coreTopology.PhysicalCoreIds.Count)
            throw new BackendException(
                "Hardware information and Windows report different physical core counts.");

        if (hardware.CcdCount == 1)
            return CoreCcdTopology.Create(
                coreTopology,
                1,
                coreTopology.PhysicalCoreIds.ToDictionary(core => core, _ => 0));

        if (validation is null ||
            validation.EnabledCoreToPhysicalCore.Count != coreTopology.PhysicalCoreIds.Count ||
            validation.PhysicalCoreSlotCount < hardware.CcdCount ||
            validation.PhysicalCoreSlotCount % hardware.CcdCount != 0)
            throw new BackendException(
                "The SMU physical-core mapping cannot be divided into the reported CCDs.");

        var slotsPerCcd = validation.PhysicalCoreSlotCount / hardware.CcdCount;
        var mapping = validation.EnabledCoreToPhysicalCore.ToDictionary(
            pair => pair.Key,
            pair => pair.Value / slotsPerCcd);
        try
        {
            return CoreCcdTopology.Create(
                coreTopology,
                hardware.CcdCount,
                mapping);
        }
        catch (ArgumentException exception)
        {
            throw new BackendException(
                "The SMU physical-core mapping does not match the reported CCD topology.",
                exception);
        }
    }
}
