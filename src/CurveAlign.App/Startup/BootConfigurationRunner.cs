using System.IO;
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
            Path.Combine(applicationRoot, "logs", "hardware-application.jsonl"));
        AppliedConfiguration? configuration = null;
        try
        {
            var taskStatus = await WindowsStartupTaskManager.GetStatusAsync(
                Path.Combine(applicationRoot, "CurveAlign.exe"),
                cancellationToken);
            if (!taskStatus.IsOperational)
                throw new InvalidOperationException(
                    "The Windows startup task does not match this CurveAlign installation: " +
                    taskStatus.Detail);
            var settings = await new SettingsStore(
                Path.Combine(applicationRoot, "settings.json"))
                .LoadAsync(cancellationToken);

            configuration = await new ApplicationConfigStore(
                    Path.Combine(applicationRoot, "configs", "active.json"))
                .LoadAsync(cancellationToken) ??
                throw new InvalidDataException(
                    "Startup application is enabled, but configs\\active.json is missing.");
            var system = WindowsSystemProbe.CollectSystemSnapshot();
            if (!system.WindowsSupported ||
                !system.IsAdministrator ||
                !system.IsAmd ||
                !system.IsRyzen)
                throw new InvalidOperationException(
                    "The Windows startup task does not have a supported elevated AMD Ryzen environment.");
            var topology = WindowsSystemProbe.CollectTopology();
            if (!WindowsSystemProbe.HasMinimumPhysicalCoreCount(
                    topology.PhysicalCores.Count))
                throw new InvalidOperationException(
                    "Windows reported too few physical cores.");

            var arcaPath = Path.Combine(
                componentRoot,
                "third_party",
                "ryzen-smu-cli",
                "ryzen-smu-cli.exe");
            var coreTopology = topology.ToCoreTopology();
            var arcaReadBackend = new RyzenSmuCliBackend(
                arcaPath,
                coreTopology,
                hardwareWritesEnabled: false,
                dotnetRoot: dotnetRoot);
            var arcaValidation = await arcaReadBackend.ValidateTopologyAsync(
                cancellationToken);
            var hardwareInfo = await new ArcaHardwareInfoProvider(
                    arcaPath,
                    dotnetRoot)
                .CaptureAsync(cancellationToken);
            var ccdTopology = HardwareCcdTopologyBuilder.Create(
                coreTopology,
                hardwareInfo.Topology,
                arcaValidation);
            ApplicationConfigurationCompatibility.Validate(
                configuration,
                system,
                topology,
                ccdTopology);

            var legacy = settings.SmuBackend == SmuBackendKind.Legacy;
            var backend = new RyzenSmuCliBackend(
                legacy
                    ? Path.Combine(
                        componentRoot,
                        "third_party",
                        "ryzen-smu-cli-legacy",
                        "ryzen-smu-cli.exe")
                    : arcaPath,
                coreTopology,
                hardwareWritesEnabled: true,
                legacyOutput: legacy,
                dotnetRoot: dotnetRoot);
            var fmaxSupported = !legacy;
            _ = await backend.ValidateTopologyAsync(cancellationToken);
            var includeFmax = settings.ApplyFmaxAtStartup;
            if (includeFmax && (!fmaxSupported || configuration.FmaxMhz is null))
                throw new InvalidOperationException(
                    "Startup FMax application requires a saved value and the Arca backend.");
            var result = await HardwareConfigurationApplier.ApplyAsync(
                backend,
                configuration.Offsets,
                includeFmax ? backend : null,
                includeFmax ? configuration.FmaxMhz : null,
                cancellationToken);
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
                Path.GetFullPath(applicationRoot),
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
