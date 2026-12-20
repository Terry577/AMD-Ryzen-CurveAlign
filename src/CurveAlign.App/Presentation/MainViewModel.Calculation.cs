// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Calculation.Engine;
using CurveAlign.Infrastructure.Persistence;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Execution;
using CurveAlign.Infrastructure.Logging;
using CurveAlign.Infrastructure.Sensors;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.App.Presentation;

public sealed partial class MainViewModel
{
    private async Task<AlignmentSessionResult> RunCalculationAsync(
        ProductSettings settings,
        IReadOnlyList<int> ranking,
        SensorOption selectedSensor,
        CalculationMode mode,
        int confirmedFmax,
        bool useStandardFmaxOnSuccess,
        CancellationToken cancellationToken)
    {
        LocalHistory.RequireClear();
        if (_cpuProfile is not
            {
                Matched: true,
                FmaxMhz: { } catalogStandardFmax,
            } || catalogStandardFmax != SelectedFmaxMhz)
        {
            throw new InvalidOperationException(
                "A local standard FMax profile is required for calculation.");
        }

        await using var resources = CreateResources(
            settings,
            cancellationToken);
        await resources.VoltageProvider.InitializeAsync(cancellationToken);
        await resources.VoltageProvider.SelectSensorAsync(
            selectedSensor.SensorId,
            cancellationToken);

        var initialOffsets = new Dictionary<int, int>(
            await resources.CurveBackend.GetOffsetsAsync(cancellationToken));
        var initialFmax = await resources.FrequencyBackend.GetFmaxAsync(
            cancellationToken);
        if (initialFmax != confirmedFmax)
            throw new InvalidOperationException(L.Format("fmax_changed", confirmedFmax, initialFmax));
        var startedAt = DateTimeOffset.UtcNow;
        var request = new CalculationStartRequest(
            Guid.NewGuid().ToString("D"), mode,
            CreateCpu(resources.Cpu, resources.Topology, resources.CcdTopology, ranking),
            new CalculationHardwareState(initialOffsets, initialFmax),
            CreateSettings(settings), settings.MeasureCurveSweep,
            RestoreInitialFmaxOnSuccess: !useStandardFmaxOnSuccess);
        if (StandardFmaxLookup.Resolve(resources.Cpu.Model).FmaxMhz != catalogStandardFmax)
            throw new InvalidOperationException("Local CPU profile changed before execution.");
        var executor = new CalculationHardwareExecutor(
            resources.CurveBackend,
            resources.FrequencyBackend,
            resources.VoltageProvider,
            resources.Workload,
            combinedHardwareStateBackend: resources.CombinedHardwareStateBackend);
        var progress = new Progress<DecisionProgress>(
            ApplyCalculationProgress);
        var execution = await executor.RunAsync(
                request, resources.EnvironmentId, resources.TopologyHash, startedAt,
                async (decision, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    var response = await _interaction.NextProfileAsync(
                        L.Format(
                            "next_profile",
                            decision.CompletedTargetMicrovolts / 1_000_000d,
                            decision.NextTargetMicrovolts / 1_000_000d),
                        L["profile_confirm_title"], token);
                    if (!response.HasValue)
                    {
                        StopAlignment();
                        throw new OperationCanceledException(token);
                    }
                    return response.Value;
                },
                progress,
                cancellationToken);
        ValidateResultCode(execution.Result.ResultCode, L.Language);
        return ConvertResult(execution, request,
            resources.Cpu,
            selectedSensor);
    }

    internal static void ValidateResultCode(
        string? resultCode,
        UiLanguage language)
    {
        if (string.IsNullOrEmpty(resultCode))
            return;
        if (string.Equals(
                resultCode,
                "fmax_unreachable_all_zero",
                StringComparison.Ordinal))
        {
            throw new InvalidCalculationResultException(
                resultCode,
                language == UiLanguage.ZhCn
                    ? "对齐结果全为零，未生成可应用配置。请核对 CPU 型号、标准 FMax 和传感器读数。"
                    : "All alignment offsets are zero. No configuration was created. Check the CPU model, standard FMax and sensor readings.");
        }

        throw new InvalidDataException(
            $"The local calculation result used an unsupported result code: {resultCode}.");
    }

    private CalculationResources CreateResources(
        ProductSettings settings,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_automaticCalculationTopologyError))
        {
            throw new InvalidOperationException(
                _automaticCalculationTopologyError);
        }

        if (_system is null ||
            _topology is null ||
            _smuCoreTopology is null ||
            _hardwareCcdTopology is null ||
            _hardwareCpu is null ||
            _runtimeHardwareInfo is null)
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        cancellationToken.ThrowIfCancellationRequested();
        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            _system,
            _hardwareCpu,
            _hardwareCcdTopology);
        var topologyHash = LocalHistory.TopologyKey(_smuCoreTopology, _hardwareCcdTopology);
        var legacyOutput = settings.SmuBackend == SmuBackendKind.Legacy;
        var curvePath = legacyOutput ? LegacySmuPath : ArcaSmuPath;
        var curveBackend = new RyzenSmuCliBackend(
            curvePath,
            _smuCoreTopology,
            true,
            legacyOutput,
            commandLogger: LogSmuCommand,
            dotnetRoot: _dotnetRoot);
        IFrequencyLimitBackend frequencyBackend = curveBackend;
        ICombinedHardwareStateBackend? combinedHardwareStateBackend = curveBackend;
        if (legacyOutput)
        {
            frequencyBackend = new RyzenSmuCliBackend(
                ArcaSmuPath,
                _smuCoreTopology,
                true,
                legacyOutput: false,
                commandLogger: LogSmuCommand,
                dotnetRoot: _dotnetRoot);
            combinedHardwareStateBackend = null;
        }
        var sampling = settings.ToSamplingSettings() with
        {
            StaleAfter = TimeSpan.FromSeconds(3),
        };
        var voltage = CreateVoltageProvider(settings, sampling);
        IWorkloadController workload = settings.UseInternalWorkload
            ? new AllLogicalWorkloadController(
                WorkloadHelperPath,
                _topology.LogicalProcessors,
                dotnetRoot: _dotnetRoot)
            : new ExternalWorkloadController();
        return new CalculationResources(
            curveBackend,
            frequencyBackend,
            combinedHardwareStateBackend,
            voltage,
            workload,
            _smuCoreTopology,
            _hardwareCcdTopology,
            _hardwareCpu,
            topologyHash,
            environmentId);
    }

    private static CalculationCpu CreateCpu(
        CpuInfo cpu,
        CoreTopology topology,
        CoreCcdTopology ccdTopology,
        IReadOnlyList<int> ranking)
    {
        var cores = new List<CalculationCore>(cpu.PhysicalCoreCount);
        foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
        {
            var ccdRanking = ranking
                .Where(core => ccdTopology.CcdFor(core) == ccdId)
                .ToArray();
            if (!ccdRanking.Order().SequenceEqual(
                    ccdTopology.CoreIdsFor(ccdId)))
            {
                throw new InvalidOperationException(
                    "The per-CCD ranking is incomplete.");
            }
            cores.AddRange(ccdRanking.Select((core, index) =>
                new CalculationCore(
                    core,
                    ccdId,
                    topology.LogicalIdsFor(core),
                    index + 1,
                    ccdId == 0 && index == 0,
                    ccdId == 0 && index == 1,
                    "hardware")));
        }
        return new CalculationCpu(
            cpu.Model,
            ccdTopology.CcdCount,
            cpu.PhysicalCoreCount,
            cpu.LogicalProcessorCount,
            cores);
    }

    private static CalculationSettings CreateSettings(
        ProductSettings settings)
    {
        return new CalculationSettings(
            settings.MinimumCoOffset,
            checked((int)Math.Round(
                settings.VoltageToleranceV * 1_000_000d,
                MidpointRounding.AwayFromZero)),
            checked((int)Math.Round(
                settings.SettleTimeSeconds * 1_000d,
                MidpointRounding.AwayFromZero)),
            settings.SampleIntervalMilliseconds,
            checked((int)Math.Round(
                settings.SampleWindowSeconds * 1_000d,
                MidpointRounding.AwayFromZero)),
            Math.Max(
                2,
                checked((int)Math.Floor(
                    settings.SampleWindowSeconds * 1_000d /
                    settings.SampleIntervalMilliseconds))),
            1_000_000,
            settings.UseMeasuredRanking,
            settings.UseInternalWorkload);
    }

    private void ApplyCalculationProgress(DecisionProgress update)
    {
        Progress = checked((int)Math.Round(
            Math.Clamp(update.ProgressPercent, 0, 100),
            MidpointRounding.AwayFromZero));
        SampleProgressText = $"{Progress}%";
        PhaseText = update.StageCode switch
        {
            "curve_sweep" => L.Language == UiLanguage.ZhCn ? "测量调校曲线" : "Measuring tuning curves",
            "zero_offset_baseline" => L["zero_offset_baseline"],
            "ranking_baseline" => L.Language == UiLanguage.ZhCn
                ? "测量核心体质"
                : "Measuring core quality",
            "alignment" => L.Language == UiLanguage.ZhCn
                ? "本地电压对齐"
                : "Local voltage alignment",
            "voltage_limit_aligned_start" => L.Language == UiLanguage.ZhCn
                ? "记录对齐档"
                : "Recording aligned profile",
            "voltage_limit" => L.Language == UiLanguage.ZhCn
                ? "负压极限测试"
                : "Voltage-limit test",
            "voltage_limit_decision" => L["profile_confirm_title"],
            "complete" => L["completed"],
            "abort" => L["failed"],
            _ => update.StageCode.Replace('_', ' '),
        };
        if (update.CcdIndex is int ccd &&
            ccd >= 0 && ccd < (_ccdTopology?.CcdCount ?? 1))
        {
            SelectCcdCore(ccd);
        }
        if (update.PhysicalCoreId is int core)
        {
            CurrentCoreText = L.Language == UiLanguage.ZhCn
                ? $"核心 {core}"
                : $"Core {core}";
            var row = CoreRows.FirstOrDefault(item => item.CoreId == core);
            if (row is not null)
            {
                row.TestCo = update.CurrentOffset;
                row.Status = update.ResultStatus is null
                    ? L["testing"]
                    : TranslateStatus(update.ResultStatus);
            }
        }
        if (update.CurrentOffset is int offset)
            CurrentCoText = offset.ToString(CultureInfo.InvariantCulture);
        if (update.ReferenceMicrovolts is long reference && reference > 0)
            ReferenceVoltageText = $"{reference / 1_000_000d:F4} V";
        LightLoadText = update.StageCode is "complete" or "abort" or
            "voltage_limit_decision"
            ? L["stopped"]
            : L["running"];
    }

    internal static async Task ExportHistoryAsync(string id, string destination)
    {
        var archive = LocalHistory.ReadSession(id);
        var target = Path.GetFullPath(destination);
        if (target.StartsWith(LocalPaths.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Choose a location outside the application data directory.");
        var temporary = target + $".{Guid.NewGuid():N}.tmp";
        var folder = Path.Combine(LocalPaths.Root, $"export-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(folder);
            await using (var file = File.Create(Path.Combine(folder, "session.json")))
                await JsonSerializer.SerializeAsync(file, archive);
            if (archive is { Session: { Status: "complete", Finished: { } ended }, Result: { } result, Restored: { } verified })
            {
                var cpu = archive.Request.Cpu;
                var windows = archive.Steps.Where(step => step.Decision is MeasureVoltageWindowDecision)
                    .Select(step => new CapturedMeasurementWindow((MeasureVoltageWindowDecision)step.Decision,
                        (VoltageWindowEvidence)step.Evidence, step.Recorded)).ToArray();
                var execution = new CalculationExecutionResult(Guid.Parse(id), archive.Session.Started, result,
                    verified.Offsets, verified.FmaxMhz, windows);
                var session = ConvertResult(execution, archive.Request, new CpuInfo("AuthenticAMD", cpu.Model,
                    cpu.PhysicalCoreCount, cpu.LogicalProcessorCount, cpu.LogicalProcessorCount > cpu.PhysicalCoreCount),
                    new SensorOption("local", "", "", "", null), ended);
                await ReportWriter.WriteBundleAsync(session, folder, new Dictionary<string, object?>
                {
                    ["reconstructed"] = true,
                    ["recorded_settings"] = archive.Request.Settings,
                    ["measure_curve_sweep"] = archive.Request.MeasureCurveSweep,
                    ["restore_initial_fmax_on_success"] = archive.Request.RestoreInitialFmaxOnSuccess,
                    ["algorithm"] = result.AlgorithmVersion,
                    ["catalog"] = archive.Session.Catalog,
                }, CancellationToken.None);
            }
            ZipFile.CreateFromDirectory(folder, temporary);
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    internal static AlignmentSessionResult ConvertResult(
        CalculationExecutionResult execution,
        CalculationStartRequest request,
        CpuInfo cpu,
        SensorOption sensor,
        DateTimeOffset? finished = null)
    {
        var local = execution.Result;
        var samples = new SampleResolver(execution.CapturedWindows, sensor);
        var coreById = request.Cpu.Cores.ToDictionary(core => core.PhysicalCoreId);
        var zeroBaselines = local.ZeroOffsetBaselines
            .Select(measurement => new ZeroOffsetBaselineResult(
                measurement.CcdId,
                measurement.PhysicalCoreId,
                ConvertMeasurement(measurement, samples),
                samples.LastCaptureTimeUtc))
            .ToArray();
        var rankingBaselines = local.RankingBaselines
            .Select(measurement => new ZeroOffsetBaselineResult(
                measurement.CcdId,
                measurement.PhysicalCoreId,
                ConvertMeasurement(measurement, samples),
                samples.LastCaptureTimeUtc))
            .ToArray();
        var results = local.AlignmentResults.Select(result =>
        {
            var status = ParseMatchStatus(result.Status);
            return new CoreAlignmentResult(
                result.PhysicalCoreId,
                coreById[result.PhysicalCoreId].LogicalProcessorIds,
                result.Rank,
                result.IsGoldCore,
                result.IsSilverCore,
                result.Offset,
                result.MeasuredMicrovolts / 1_000_000d,
                result.ReferenceMicrovolts / 1_000_000d,
                (result.MeasuredMicrovolts - result.ReferenceMicrovolts) /
                1_000_000d,
                status == MatchStatus.Matched,
                status,
                result.Measurements
                    .Select(measurement => ConvertMeasurement(measurement, samples))
                    .ToArray())
            {
                CcdId = result.CcdId,
            };
        }).ToArray();
        var ccdResults = local.CcdResults.Select(result =>
            new CcdAlignmentResult(
                result.CcdId,
                result.ReferenceCoreId,
                result.ReferenceMicrovolts / 1_000_000d,
                result.Ranking)).ToArray();
        var profiles = (local.VoltageLimitProfiles ?? [])
            .Select(profile => ConvertProfile(profile, samples))
            .ToArray();
        var primaryCcd = ccdResults.FirstOrDefault();
        var session = new AlignmentSessionResult(
            execution.SessionId.ToString("D"),
            cpu,
            execution.StartedAt,
            finished ?? DateTimeOffset.UtcNow,
            primaryCcd?.ReferenceCoreId ?? -1,
            primaryCcd?.ReferenceVoltageV ?? double.NaN,
            results,
            "completed",
            sensor.SensorId,
            ccdResults.SelectMany(ccd => ccd.CoreRanking).ToArray(),
            RestoredToZero: execution.RestoredOffsets.Values.All(value => value == 0),
            request.InitialHardware.FmaxMhz,
            local.EffectiveFmaxMhz,
            RestoredFmax: true,
            profiles.Where(profile => !profile.IsDefaultProfile).ToArray())
        {
            RestoredOriginalHardwareState =
                request.InitialHardware.Offsets.Count == execution.RestoredOffsets.Count &&
                request.InitialHardware.Offsets.All(pair =>
                    execution.RestoredOffsets.TryGetValue(pair.Key, out var restored) &&
                    restored == pair.Value) && request.InitialHardware.FmaxMhz == execution.RestoredFmaxMhz,
            InitialOffsets = new Dictionary<int, int>(
                request.InitialHardware.Offsets),
            RestoredOffsets = new Dictionary<int, int>(execution.RestoredOffsets),
            RestoreTargetFmaxMhz = execution.RestoredFmaxMhz,
            RestoredFmaxMhz = execution.RestoredFmaxMhz,
            FmaxRestoreSource = request.RestoreInitialFmaxOnSuccess ? "pre_run" : "local_catalog",
            CcdCount = request.Cpu.CcdCount,
            CcdResults = ccdResults,
            ZeroOffsetBaselines = zeroBaselines,
            RankingBaselines = rankingBaselines,
            AlignedStartingProfiles = profiles
                .Where(profile => profile.IsDefaultProfile)
                .ToArray(),
        };
        return session;
    }

    private static VoltageProfileResult ConvertProfile(
        VoltageLimitProfileResult profile,
        SampleResolver samples) =>
        new(
            profile.TargetMicrovolts / 1_000_000d,
            profile.IsDefaultProfile || profile.IsAlignedStartingProfile,
            profile.Results.Select(result =>
            {
                var measured = result.MeasuredMicrovolts / 1_000_000d;
                var target = result.TargetMicrovolts / 1_000_000d;
                return new VoltageProfileCoreResult(
                    result.PhysicalCoreId,
                    result.Offset,
                    measured,
                    target,
                    measured - target,
                    ParseMatchStatus(result.Status),
                    result.Measurements.Select(measurement =>
                        ConvertMeasurement(measurement, samples)).ToArray());
            }).ToArray(),
            samples.LastCaptureTimeUtc)
        {
            CcdId = profile.CcdId,
        };

    private static CandidateMeasurement ConvertMeasurement(
        MeasurementResult measurement,
        SampleResolver samples)
    {
        var captured = samples.Take(measurement.Samples);
        return new CandidateMeasurement(
            measurement.PhysicalCoreId,
            measurement.Offset,
            measurement.RepresentativeMicrovolts / 1_000_000d,
            measurement.ReferenceMicrovolts / 1_000_000d,
            measurement.AbsoluteErrorMicrovolts / 1_000_000d,
            new VoltageStatistics(
                measurement.Statistics.SampleCount,
                measurement.Statistics.MinimumMicrovolts / 1_000_000d,
                measurement.Statistics.MaximumMicrovolts / 1_000_000d,
                measurement.Statistics.MeanMicrovolts / 1_000_000d,
                measurement.Statistics.MedianMicrovolts / 1_000_000d,
                measurement.Statistics.TrimmedMeanMicrovolts / 1_000_000d,
                measurement.Statistics.StandardDeviationMicrovolts / 1_000_000d,
                measurement.Statistics.AverageIntervalMilliseconds,
                measurement.Statistics.MaximumIntervalMilliseconds),
            captured.CapturedAtUtc,
            captured.Samples);
    }

    private static MatchStatus ParseMatchStatus(string value) => value switch
    {
        "matched" => MatchStatus.Matched,
        "nearest_match" => MatchStatus.NearestMatch,
        "limit_reached" => MatchStatus.LimitReached,
        "measurement_unstable" => MatchStatus.MeasurementUnstable,
        "sensor_failure" => MatchStatus.SensorFailure,
        "cancelled" => MatchStatus.Cancelled,
        _ => MatchStatus.Failed,
    };

    private void LogSmuCommand(
        CurveAlign.Infrastructure.Processes.CommandResult result)
    {
        if (_logger is null)
            return;
        _ = _logger.WriteAsync("info", "smu_command", new Dictionary<string, object?>
        {
            ["arguments"] = result.Arguments.Skip(1).ToArray(),
            ["stdout"] = result.StandardOutput,
            ["stderr"] = result.StandardError,
        });
    }

    private sealed class CalculationResources(
        ICurveOptimizerBackend curveBackend,
        IFrequencyLimitBackend frequencyBackend,
        ICombinedHardwareStateBackend? combinedHardwareStateBackend,
        IVoltageProvider voltageProvider,
        IWorkloadController workload,
        CoreTopology topology,
        CoreCcdTopology ccdTopology,
        CpuInfo cpu,
        string topologyHash,
        string environmentId) : IAsyncDisposable
    {
        public ICurveOptimizerBackend CurveBackend { get; } = curveBackend;
        public IFrequencyLimitBackend FrequencyBackend { get; } = frequencyBackend;
        public ICombinedHardwareStateBackend? CombinedHardwareStateBackend { get; } =
            combinedHardwareStateBackend;
        public IVoltageProvider VoltageProvider { get; } = voltageProvider;
        public IWorkloadController Workload { get; } = workload;
        public CoreTopology Topology { get; } = topology;
        public CoreCcdTopology CcdTopology { get; } = ccdTopology;
        public CpuInfo Cpu { get; } = cpu;
        public string TopologyHash { get; } = topologyHash;
        public string EnvironmentId { get; } = environmentId;

        public async ValueTask DisposeAsync()
        {
            Exception? error = null;
            try
            {
                await Workload.DisposeAsync();
            }
            catch (Exception exception)
            {
                error = exception;
            }
            try
            {
                await VoltageProvider.DisposeAsync();
            }
            catch (Exception exception)
            {
                error ??= exception;
            }
            if (error is not null)
                throw error;
        }
    }

    private sealed class SampleResolver(
        IReadOnlyList<CapturedMeasurementWindow> windows,
        SensorOption sensor)
    {
        private readonly Dictionary<long, DateTimeOffset> _captured = windows
            .SelectMany(window => window.Evidence.Samples.Select(sample =>
                (sample.TimestampNanoseconds, window.CapturedAtUtc)))
            .GroupBy(pair => pair.TimestampNanoseconds)
            .ToDictionary(group => group.Key, group => group.First().CapturedAtUtc);

        public DateTimeOffset LastCaptureTimeUtc { get; private set; } =
            windows.Count == 0 ? DateTimeOffset.UtcNow : windows[^1].CapturedAtUtc;

        public (DateTimeOffset CapturedAtUtc, IReadOnlyList<VoltageSample> Samples)
            Take(IReadOnlyList<RawVoltageSample> samples)
        {
            var converted = samples.Select((sample, i) => new VoltageSample(
                sample.TimestampNanoseconds, _captured[sample.TimestampNanoseconds],
                sample.Microvolts / 1_000_000d, sensor.SensorId, "local_executor")
            { Sequence = i + 1, UpdateSequence = i + 1, ValueChanged = true }).ToArray();
            if (samples.Count > 0)
                LastCaptureTimeUtc = _captured[samples[^1].TimestampNanoseconds];
            return (LastCaptureTimeUtc, converted);
        }
    }
}

public sealed class InvalidCalculationResultException : Exception
{
    public InvalidCalculationResultException(string resultCode, string message)
        : base(message)
    {
        ResultCode = resultCode;
    }

    public string ResultCode { get; }
}
