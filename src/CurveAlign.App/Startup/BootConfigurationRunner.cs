// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.App.Startup;

internal static class BootConfigurationRunner
{
    internal static async Task<int> RunAsync(
        string applicationRoot,
        string componentRoot,
        string? dotnetRoot,
        CancellationToken cancellationToken)
    {
        applicationRoot = Path.GetFullPath(applicationRoot);
        componentRoot = Path.GetFullPath(componentRoot);
        var audit = new ApplicationAuditWriter(
            Path.Combine(LocalPaths.Root, "logs", "hardware-application.jsonl"));
        AppliedConfiguration? configuration = null;
        try
        {
            await WindowsStartupTaskManager.CheckLegacyTaskAsync(cancellationToken);
            var taskStatus = await WindowsStartupTaskManager.GetStatusAsync(
                Path.Combine(applicationRoot, "CurveAlign.exe"),
                cancellationToken);
            if (!taskStatus.IsOperational)
                throw new InvalidOperationException(
                    "The Windows startup task does not match this CurveAlign installation: " +
                    taskStatus.Detail);
            var settings = await new SettingsStore(
                    LocalPaths.Settings)
                .LoadAsync(cancellationToken);

            if (!settings.ApplySavedConfigurationAtStartup || LocalHistory.RequiresReview)
                throw new InvalidOperationException("Startup disabled or recovery required.");
            var system = WindowsSystemProbe.CollectSystemSnapshot();
            if (!system.WindowsSupported ||
                !system.IsAdministrator)
                throw new InvalidOperationException(
                    "The Windows startup task does not have a supported elevated environment.");

            var legacy = settings.SmuBackend == SmuBackendKind.Legacy;
            var legacyPath = legacy ? LegacyBackendFiles.Verify(applicationRoot) : null;
            var arcaPath = Path.Combine(
                componentRoot,
                "third_party",
                "ryzen-smu-cli",
                "ryzen-smu-cli.exe");
            var hardwareInfo = await new ArcaHardwareInfoProvider(
                    arcaPath,
                    dotnetRoot)
                .CaptureAsync(cancellationToken);
            var arcaProbe = new RyzenSmuCliBackend(
                arcaPath,
                hardwareWritesEnabled: false,
                dotnetRoot: dotnetRoot);
            var liveOffsets = await arcaProbe.GetOffsetsAsync(cancellationToken);
            if (!WindowsSystemProbe.HasMinimumPhysicalCoreCount(liveOffsets.Count))
                throw new InvalidOperationException(
                    "The SMU returned too few operational CO offsets.");

            // The compact --get-offsets-terse namespace is authoritative. The
            // headless boot operation neither schedules workloads nor needs
            // Windows physical-core, logical-thread, CCD, or fused-slot data.
            var coreTopology = CoreTopology.Create(
                liveOffsets.Keys.ToDictionary(
                    core => core,
                    core => (IEnumerable<int>)[core]));
            var cpu = new CpuInfo(
                "AuthenticAMD",
                hardwareInfo.Hardware.Cpu,
                liveOffsets.Count,
                Math.Max(
                    liveOffsets.Count,
                    hardwareInfo.Topology.LogicalProcessorCount),
                hardwareInfo.Topology.LogicalProcessorCount > liveOffsets.Count);
            configuration = await new LastAppliedConfigurationStore(
                    LocalPaths.Boot)
                .LoadAsync(
                cancellationToken) ??
                throw new InvalidDataException(
                    "A valid local startup snapshot is required.");
            ApplicationConfigurationCompatibility.ValidateForBoot(
                configuration,
                cpu,
                liveOffsets.Keys);

            if (configuration.BootBackend != settings.SmuBackend.ToString() ||
                !string.Equals(configuration.BootExecutable, Path.GetFullPath(Path.Combine(applicationRoot, "CurveAlign.exe")),
                    StringComparison.OrdinalIgnoreCase) ||
                cpu.LogicalProcessorCount != configuration.LogicalProcessorCount ||
                !string.Equals(configuration.EnvironmentId, WindowsSystemProbe.ComputeEnvironmentIdentity(
                    system, cpu, new CoreCcdTopology(configuration.CoreToCcd)), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The boot installation, hardware or backend has changed.");
            var backend = new RyzenSmuCliBackend(
                legacyPath ?? arcaPath,
                coreTopology,
                hardwareWritesEnabled: true,
                legacyOutput: legacy,
                dotnetRoot: dotnetRoot);
            var frequencyBackend = legacy
                ? new RyzenSmuCliBackend(
                    arcaPath,
                    coreTopology,
                    hardwareWritesEnabled: true,
                    legacyOutput: false,
                    dotnetRoot: dotnetRoot)
                : backend;
            await backend.ValidateTopologyAsync(cancellationToken);
            var includeFmax = settings.ApplyFmaxAtStartup;
            if (includeFmax && configuration.FmaxMhz is null)
                throw new InvalidOperationException(
                    "The local startup configuration does not contain an FMax value.");
            if (includeFmax != configuration.ApplyFmax)
                throw new InvalidDataException("The saved FMax choice has changed.");
            var originalFmax = includeFmax ? await frequencyBackend.GetFmaxAsync(cancellationToken) : (int?)null;
            var result = await HardwareConfigurationApplier.ApplyAsync(
                backend,
                configuration.Offsets,
                includeFmax ? frequencyBackend : null,
                includeFmax ? configuration.FmaxMhz : null,
                cancellationToken,
                beforeWrite: (co, mhz) => LocalHistory.BeginVerifiedChange("startup", liveOffsets, originalFmax, co, mhz));
            LocalHistory.FinishChange();
            await audit.WriteAsync(
                "windows_boot_apply",
                true,
                AuditData(
                    configuration,
                    result.PreviousOffsets,
                    result.AppliedOffsets,
                    result.PreviousFmaxMhz,
                    result.AppliedFmaxMhz,
                    null),
                CancellationToken.None);
            return 0;
        }
        catch (Exception exception)
        {
            await TryWriteFailureAuditAsync(
                audit,
                configuration,
                exception);
            return 1;
        }
    }

    internal static async Task WriteBootstrapFailureAsync(
        string applicationRoot,
        Exception exception)
    {
        var audit = new ApplicationAuditWriter(
            Path.Combine(
                LocalPaths.Root,
                "logs",
                "hardware-application.jsonl"));
        await TryWriteFailureAuditAsync(audit, null, exception);
    }

    private static async Task TryWriteFailureAuditAsync(
        ApplicationAuditWriter audit,
        AppliedConfiguration? configuration,
        Exception exception)
    {
        try
        {
            await audit.WriteAsync(
                "windows_boot_apply",
                false,
                AuditData(
                    configuration,
                    null,
                    configuration?.Offsets,
                    null,
                    configuration?.FmaxMhz,
                    exception),
                CancellationToken.None);
        }
        catch (Exception auditException) when (
            auditException is IOException or UnauthorizedAccessException)
        {
            // The headless task has no UI; its process exit code remains the final signal.
        }
    }

    private static Dictionary<string, object?> AuditData(
        AppliedConfiguration? configuration,
        IReadOnlyDictionary<int, int>? previousOffsets,
        IReadOnlyDictionary<int, int>? targetOffsets,
        int? previousFmax,
        int? targetFmax,
        Exception? exception) =>
        new Dictionary<string, object?>
        {
            ["source_kind"] = configuration?.SourceKind,
            ["source_report"] = configuration?.SourceReportPath,
            ["previous_offsets"] = previousOffsets,
            ["target_offsets"] = targetOffsets,
            ["previous_fmax_mhz"] = previousFmax,
            ["target_fmax_mhz"] = targetFmax,
            ["error"] = exception?.Message,
            ["rollback_succeeded"] =
                (exception as HardwareConfigurationApplyException)?.RollbackSucceeded,
            ["rollback_error"] =
                (exception as HardwareConfigurationApplyException)?.RollbackError?.Message,
        };
}
