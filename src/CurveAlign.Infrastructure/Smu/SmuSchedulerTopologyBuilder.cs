using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Smu;

/// <summary>
/// Combines the SMU-authoritative physical-core topology with the logical
/// processor affinities currently exposed by the Windows scheduler.
/// </summary>
public static class SmuSchedulerTopologyBuilder
{
    public static CoreTopology Create(
        HardwareTopologyDetails hardware,
        WindowsTopologySnapshot windowsTopology)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        ArgumentNullException.ThrowIfNull(windowsTopology);

        if (hardware.PhysicalCoreCount <= 0)
            throw new BackendException(
                "SMU hardware information does not contain an enabled physical-core count.");

        var schedulerCores = windowsTopology.PhysicalCores
            .OrderBy(core => core.PhysicalCoreId)
            .ToArray();
        if (schedulerCores.Length != hardware.PhysicalCoreCount)
            throw SchedulerMismatch(
                $"SMU reports {hardware.PhysicalCoreCount} enabled physical cores, " +
                $"but the OS scheduler exposes {schedulerCores.Length} physical cores");

        if (schedulerCores.Select(core => core.PhysicalCoreId).Distinct().Count() !=
            schedulerCores.Length)
        {
            throw SchedulerMismatch(
                "the OS scheduler returned duplicate physical-core records");
        }

        if (schedulerCores.Any(core =>
                core.LogicalProcessors is null || core.LogicalProcessors.Count == 0))
        {
            throw SchedulerMismatch(
                "one or more OS scheduler physical cores have no logical affinity");
        }
        if (hardware.ThreadsPerCore is < 1 or > 2 ||
            schedulerCores.Any(core =>
                core.LogicalProcessors.Count > hardware.ThreadsPerCore))
        {
            throw SchedulerMismatch(
                "one or more OS scheduler cores expose more logical affinities " +
                "than the SMU-reported threads-per-core capacity");
        }

        var schedulerLogicalProcessors = schedulerCores
            .SelectMany(core => core.LogicalProcessors)
            .ToArray();
        if (schedulerLogicalProcessors.Length > hardware.LogicalProcessorCount)
        {
            throw SchedulerMismatch(
                $"the OS scheduler exposes {schedulerLogicalProcessors.Length} logical " +
                $"processors, above the SMU-reported capacity of " +
                $"{hardware.LogicalProcessorCount}");
        }
        if (schedulerLogicalProcessors
                .Select(processor => processor.GlobalId)
                .Distinct()
                .Count() != schedulerLogicalProcessors.Length)
        {
            throw SchedulerMismatch(
                "the OS scheduler returned duplicate logical processor affinities");
        }
        if (schedulerLogicalProcessors.Length !=
            windowsTopology.LogicalProcessorCount)
        {
            throw SchedulerMismatch(
                "the OS processor-group totals do not match the per-core affinities");
        }

        try
        {
            // The dictionary keys are deliberately generated from the SMU's enabled-core
            // sequence. Windows contributes affinity locations only; its CPU identity and
            // physical-core IDs are not treated as hardware authority.
            return CoreTopology.Create(
                schedulerCores.Select((core, smuCoreId) => (core, smuCoreId))
                    .ToDictionary(
                        pair => pair.smuCoreId,
                        pair => pair.core.LogicalProcessors.Select(
                            processor => processor.GlobalId)));
        }
        catch (ArgumentException exception)
        {
            throw new BackendException(
                "OS scheduler mismatch: logical processor affinities cannot be mapped " +
                "one-to-one onto the SMU enabled physical cores.",
                exception);
        }
    }

    private static BackendException SchedulerMismatch(string detail) =>
        new(
            "OS scheduler mismatch: " + detail +
            ". CurveAlign cannot safely schedule per-core workloads.");
}
