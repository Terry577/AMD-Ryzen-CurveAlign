// SPDX-License-Identifier: GPL-3.0-only
using System.IO;
using CurveAlign.Calculation.Engine;
using CurveAlign.Core;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.App.Presentation;

internal sealed record TuningCheckupContext(
    string CpuModel,
    string EnvironmentId,
    string TopologyHash,
    int PhysicalCoreCount,
    int CcdCount,
    int StandardFmaxMhz,
    int FmaxMhz,
    IReadOnlyDictionary<int, int> Offsets,
    string ArcaVersion,
    IReadOnlyDictionary<int, IReadOnlyList<ProcessorCoordinate>> PhysicalTopology,
    IReadOnlyList<LogicalProcessorLocation> LogicalProcessors,
    string ArcaPath,
    string WorkloadHelperPath,
    string? DotnetRoot,
    IReadOnlyDictionary<int, int>? AlignedOffsets,
    IReadOnlyDictionary<int, int>? AlignedMinus8Offsets);

internal sealed record TuningCheckupHardwareState(
    IReadOnlyDictionary<int, int> Offsets,
    int FmaxMhz);

public sealed partial class MainViewModel
{
    private static string TemperatureReferenceRevision => StandardFmaxLookup.TemperatureReference;
    private readonly TuningCheckupReportStore _tuningCheckupReportStore;
    private readonly object _tuningCheckupSessionGate = new();
    private TuningCheckupViewModel? _activeTuningCheckupSession;

    internal void RegisterTuningCheckupSession(TuningCheckupViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        lock (_tuningCheckupSessionGate)
        {
            if (_activeTuningCheckupSession is not null &&
                !ReferenceEquals(_activeTuningCheckupSession, session))
            {
                throw new InvalidOperationException(
                    "Only one Tuning Checkup session may be active.");
            }
            _activeTuningCheckupSession = session;
        }
    }

    internal void UnregisterTuningCheckupSession(TuningCheckupViewModel session)
    {
        lock (_tuningCheckupSessionGate)
        {
            if (ReferenceEquals(_activeTuningCheckupSession, session))
                _activeTuningCheckupSession = null;
        }
    }

    private async Task DrainTuningCheckupSessionAsync()
    {
        TuningCheckupViewModel? session;
        lock (_tuningCheckupSessionGate)
            session = _activeTuningCheckupSession;
        if (session is not null)
            await session.DisposeAsync();
        lock (_tuningCheckupSessionGate)
        {
            if (ReferenceEquals(_activeTuningCheckupSession, session))
                _activeTuningCheckupSession = null;
        }
    }

    internal async Task<TuningCheckupContext> CreateTuningCheckupContextAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        if (IsBusy || IsInitializing ||
            _system is null || _topology is null || _smuCoreTopology is null ||
            _hardwareCcdTopology is null || _hardwareCpu is null ||
            _runtimeHardwareInfo is null || !File.Exists(ArcaSmuPath) ||
            !File.Exists(WorkloadHelperPath))
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        await EnsureCpuProfileAvailableAsync(cancellationToken);
        var system = _system;
        var windowsTopology = _topology;
        var smuTopology = _smuCoreTopology;
        var ccdTopology = _hardwareCcdTopology;
        var cpu = _hardwareCpu;
        var hardwareInfo = _runtimeHardwareInfo;
        if (system is null || windowsTopology is null || smuTopology is null ||
            ccdTopology is null || cpu is null || hardwareInfo is null)
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        var logical = windowsTopology.LogicalProcessors
            .OrderBy(value => value.GlobalId)
            .ToArray();
        if (logical.Length is < 1 or > 256)
        {
            throw new InvalidOperationException(
                L.Language == UiLanguage.ZhCn
                    ? "当前逻辑处理器数量超出调校体检支持的 1–256 范围。"
                    : "The logical-processor count is outside the 1–256 range supported by Tuning Checkup.");
        }
        var physical = smuTopology.PhysicalCoreIds.ToDictionary(
            core => core,
            core => (IReadOnlyList<ProcessorCoordinate>)smuTopology
                .LogicalIdsFor(core)
                .Select(id => logical.Single(value => value.GlobalId == id))
                .Select(value => new ProcessorCoordinate(value.Group, value.ProcessorNumber))
                .OrderBy(value => value.Group)
                .ThenBy(value => value.Processor)
                .ToArray());
        if (physical.Count != cpu.PhysicalCoreCount ||
            physical.Values.Any(value => value.Count == 0) ||
            physical.Values.SelectMany(value => value).Distinct().Count() != logical.Length)
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }

        var backend = new RyzenSmuCliBackend(
            ArcaSmuPath,
            smuTopology,
            hardwareWritesEnabled: false,
            legacyOutput: false,
            dotnetRoot: _dotnetRoot);
        await backend.ValidateTopologyAsync(cancellationToken);
        var state = await backend.ReadHardwareStateAsync(cancellationToken);
        var arcaVersion = await backend.GetVersionAsync(cancellationToken);
        var standardFmax = _cpuProfile is { Matched: true, FmaxMhz: { } catalogFmax }
            ? catalogFmax
            : state.FmaxMhz;
        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            system,
            cpu,
            ccdTopology);
        var topologyHash = LocalHistory.TopologyKey(smuTopology, ccdTopology);
        var curves = LocalHistory.Tuning(cpu.Model, environmentId, topologyHash,
            cpu.PhysicalCoreCount, ccdTopology.CcdCount, standardFmax).CurveSet;
        var aligned = curves?.Aligned.Offsets.ToDictionary(o => o.CoreIndex, o => o.Offset);
        var alignedMinus8 = curves?.AlignedMinus8.Offsets.ToDictionary(o => o.CoreIndex, o => o.Offset);
        return new TuningCheckupContext(
            cpu.Model,
            environmentId,
            topologyHash,
            cpu.PhysicalCoreCount,
            ccdTopology.CcdCount,
            standardFmax,
            state.FmaxMhz,
            new Dictionary<int, int>(state.Offsets),
            arcaVersion,
            physical,
            logical,
            ArcaSmuPath,
            WorkloadHelperPath,
            _dotnetRoot,
            aligned,
            alignedMinus8);
    }

    internal static TuningCheckupProfile? GetTemperatureProfile(TuningCheckupContext context)
    {
        var limit = StandardFmaxLookup.TemperatureLimit(context.CpuModel);
        return limit is null ? null : new TuningCheckupProfile(context.CpuModel,
            context.EnvironmentId, context.TopologyHash, context.StandardFmaxMhz, limit,
            TemperatureReferenceRevision, ProfileHash(context.StandardFmaxMhz, limit));
    }

    private static string ProfileHash(int fmax, int? limit) => CheckupReview.ProfileHash(fmax, limit);

    internal static async Task<TuningCheckupHardwareState> ReadTuningCheckupHardwareStateAsync(
        TuningCheckupContext context,
        CancellationToken cancellationToken)
    {
        var topology = CoreTopology.Create(context.PhysicalTopology.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Select(coordinate =>
                context.LogicalProcessors.Single(processor =>
                    processor.Group == coordinate.Group &&
                    processor.ProcessorNumber == coordinate.Processor).GlobalId)));
        var backend = new RyzenSmuCliBackend(
            context.ArcaPath,
            topology,
            hardwareWritesEnabled: false,
            legacyOutput: false,
            dotnetRoot: context.DotnetRoot);
        await backend.ValidateTopologyAsync(cancellationToken);
        var state = await backend.ReadHardwareStateAsync(cancellationToken);
        return new TuningCheckupHardwareState(
            new Dictionary<int, int>(state.Offsets),
            state.FmaxMhz);
    }

    internal static (string Revision, string PayloadSha256)
        MissingTuningCheckupProfileIdentity(int standardFmaxMhz) =>
        (
            TemperatureReferenceRevision,
            ProfileHash(standardFmaxMhz, null)
        );

    internal Task DeleteTuningCheckupReportAsync(Guid id, CancellationToken token)
    {
        EnsureProductionActionsAllowed();
        return _tuningCheckupReportStore.DeleteAsync(id, token);
    }

    internal async Task SaveTuningCheckupReportAsync(
        TuningCheckupLocalReport report,
        CancellationToken cancellationToken) =>
        await _tuningCheckupReportStore.SaveAsync(report, cancellationToken);

    internal Task<IReadOnlyList<TuningCheckupLocalReport>> LoadTuningCheckupReportsAsync(
        CancellationToken cancellationToken) =>
        _tuningCheckupReportStore.LoadAsync(cancellationToken);

    internal Task<HardwareActivityOwner.HardwareActivityLease> BeginTuningCheckupActivityAsync(
        Func<ValueTask> cleanup,
        CancellationToken cancellationToken) =>
        _hardwareActivityOwner.ReplaceAsync(cleanup, cancellationToken);

}
