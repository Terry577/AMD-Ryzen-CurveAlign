// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Smu;

/// <summary>
/// Assigns Windows scheduler affinities to the compact operational CO indexes
/// returned by Arca. The SMU offset list is the sole authority for the number
/// of controllable cores; Windows is used only to retain logical-processor
/// group/affinity information for workload scheduling and telemetry.
/// </summary>
public static class SmuSchedulerTopologyBuilder
{
    public static CoreTopology Create(
        int operationalCoreCount,
        WindowsTopologySnapshot windowsTopology)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(
            operationalCoreCount,
            1,
            nameof(operationalCoreCount));
        ArgumentNullException.ThrowIfNull(windowsTopology);

        var schedulerCores = windowsTopology.PhysicalCores
            .OrderBy(core => core.PhysicalCoreId)
            .ToArray();
        if (schedulerCores.Any(core =>
                core.LogicalProcessors is null || core.LogicalProcessors.Count == 0))
        {
            throw SchedulerMismatch(
                "one or more scheduler cores have no logical affinity");
        }
        if (schedulerCores.Length != operationalCoreCount)
        {
            throw SchedulerMismatch(
                $"Arca returned {operationalCoreCount} operational CO offsets, but " +
                $"Windows exposes {schedulerCores.Length} scheduler physical-core records. " +
                "Automatic per-core workloads cannot safely infer SMT sibling mapping");
        }

        var logicalProcessors = windowsTopology.LogicalProcessors
            .OrderBy(processor => processor.GlobalId)
            .ToArray();
        if (logicalProcessors.Length != windowsTopology.LogicalProcessorCount)
        {
            throw SchedulerMismatch(
                $"Windows reports {windowsTopology.LogicalProcessorCount} active logical " +
                $"processors, but its scheduler core records contain " +
                $"{logicalProcessors.Length} affinities");
        }
        if (logicalProcessors
                .Select(processor => processor.GlobalId)
                .Distinct()
                .Count() != logicalProcessors.Length)
        {
            throw SchedulerMismatch(
                "the scheduler returned duplicate logical processor affinities");
        }

        // Preserve Windows' SMT sibling grouping while deliberately discarding
        // its physical-core identifiers. Sorting scheduler records and assigning
        // compact indexes is safe only after the counts match exactly.
        var mapping = schedulerCores
            .Select((core, compactIndex) => (core, compactIndex))
            .ToDictionary(
                pair => pair.compactIndex,
                pair => pair.core.LogicalProcessors
                    .Select(processor => processor.GlobalId));

        try
        {
            return CoreTopology.Create(mapping);
        }
        catch (ArgumentException exception)
        {
            throw new BackendException(
                "OS scheduler affinities could not be assigned to the compact " +
                "operational CO indexes.",
                exception);
        }
    }

    private static BackendException SchedulerMismatch(string detail) =>
        new("OS scheduler affinity mismatch: " + detail + ".");
}
