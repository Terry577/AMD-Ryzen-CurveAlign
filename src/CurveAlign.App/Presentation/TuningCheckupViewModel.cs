// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CurveAlign.Core;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Sensors;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.App.Presentation;

internal sealed record TuningCheckupOffsetRow(int CoreIndex, int Offset);

internal sealed record TuningCheckupBoostRow(
    int CoreIndex,
    int AverageEffectiveFrequencyMhz,
    int PeakEffectiveFrequencyMhz,
    int AverageVcoreMicrovolts,
    bool BackgroundLoadUncertain)
{
    public string FrequencyText =>
        $"{AverageEffectiveFrequencyMhz.ToString(CultureInfo.CurrentCulture)} / " +
        $"{PeakEffectiveFrequencyMhz.ToString(CultureInfo.CurrentCulture)} MHz";
    public string VcoreText =>
        $"{(AverageVcoreMicrovolts / 1_000_000d).ToString("F4", CultureInfo.CurrentCulture)} V";
}

internal sealed record TuningCheckupHistoryRow(
    TuningCheckupLocalReport Report,
    string CompletedText,
    string CompatibilityText,
    string ConfigurationText,
    string EvidenceText)
{
    public Guid ReportId => Report.ReportId;
}

internal sealed class TuningCheckupViewModel : ObservableObject, IAsyncDisposable
{
    private const int TelemetryIntervalMilliseconds = 500;
    private readonly MainViewModel _host;
    private readonly SynchronizationContext _uiContext;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _runtimeGate = new(1, 1);
    private readonly object _captureGate = new();
    private readonly object _testCancellationGate = new();
    private readonly object _activeRunGate = new();
    private readonly object _controlTasksGate = new();
    private readonly object _disposeTaskGate = new();
    private readonly HashSet<Task> _controlTasks = [];
    private readonly List<CapturedTelemetry> _liveCaptures = [];
    private readonly List<CapturedTelemetry> _testCaptures = [];
    private CancellationTokenSource? _streamCancellation;
    private CancellationTokenSource? _testCancellation;
    private ArcaSystemTelemetryProvider? _telemetry;
    private HeavyLoadController? _heavyWorkload;
    private BoostProbeController? _boostProbe;
    private Task? _telemetryTask;
    private Task? _failureCleanupTask;
    private Task _activeRunTask = Task.CompletedTask;
    private Task? _disposeTask;
    private HardwareActivityOwner.HardwareActivityLease? _activityLease;
    private CancellationTokenSource? _activityCancellation;
    private long _activityGeneration;
    private TuningCheckupContext? _context;
    private const string WorkloadSuite = CheckupReview.WorkloadSuite;
    private TuningCheckupProfile? _profile;
    private TuningCheckupHistoryRow? _selectedHistory;
    private HeavyWorkloadProgress? _latestHeavyProgress;
    private int _phase = (int)TuningCheckupPhase.Idle;
    private int _workloadHeartbeatCount;
    private int _minimumSteadyActiveWorkers = int.MaxValue;
    private int _steadyWorkersHealthy = 1;
    private int _telemetryFaulted;
    private int _thermalStop;
    private int _sessionTemperaturePeakMilliCelsius = int.MinValue;
    private int _sessionPowerPeakMilliwatts;
    private bool _isInitializing;
    private bool _isTelemetryAvailable;
    private bool _isTestRunning;
    private bool _disposed;
    private string _statusText;
    private string _phaseText = "—";
    private string _temperatureCurrentText = "—";
    private string _temperatureAverageText = "—";
    private string _temperaturePeakText = "—";
    private string _temperatureHeadroomText = "—";
    private string _temperatureIcon = "?";
    private string _frequencyCurrentText = "—";
    private string _frequencyRangeText = "—";
    private string _frequencyFmaxText = "—";
    private string _frequencyIcon = "?";
    private string _powerCurrentText = "—";
    private string _powerAverageText = "—";
    private string _powerPeakText = "—";
    private string _powerIcon = "?";
    private string _vcoreCurrentText = "—";
    private string _coRangeText = "—";
    private string _vcoreIcon = "?";
    private string _thermalConclusion = "—";
    private string _frequencyConclusion = "—";
    private string _coConclusion = "—";
    private string _thermalEvidenceIcon = "?";
    private string _frequencyEvidenceIcon = "?";
    private string _coEvidenceIcon = "?";
    private string _comparisonText = "—";
    private bool _hasResult;

    private sealed record CapturedTelemetry(
        long StopwatchTimestamp,
        TuningCheckupObservation Observation,
        PhysicalCoreTelemetry Physical);

    public TuningCheckupViewModel(MainViewModel host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();
        L = host.L;
        _statusText = Zh(
            "正在准备只读调校体检…",
            "Preparing the read-only tuning checkup…");
        StartCommand = new AsyncCommand(
            StartTrackedCheckupAsync,
            () => CanStart,
            host.HandleResultApplicationError);
        StopCommand = new RelayCommand(
            StopTest,
            () => IsTestRunning);
        RestartTelemetryCommand = new AsyncCommand(
            () => TrackControlOperation(RestartTelemetryCoreAsync),
            () => !IsInitializing && !IsTestRunning,
            host.HandleResultApplicationError);
        OpenTuningCurvesCommand = new AsyncCommand(
            OpenTuningCurvesAsync,
            () => !IsInitializing && !IsTestRunning,
            host.HandleResultApplicationError);
    }

    internal void PrepareForScreenshot()
    {
        if (!_host.IsScreenshotMode)
            throw new InvalidOperationException("The Tuning Checkup fixture is screenshot-only.");
        StatusText = Zh(
            "体检完成：只读证据已保存；结果不会自动写入硬件。",
            "Checkup complete: read-only evidence saved; results are never written automatically.");
        PhaseText = PhaseLabel(TuningCheckupPhase.Completed);
        TemperatureCurrentText = "71.8 °C";
        TemperatureAverageText = Zh("30 秒平均 70.9 °C", "30 s average 70.9 °C");
        TemperaturePeakText = Zh("会话峰值 73.1 °C", "Session peak 73.1 °C");
        TemperatureHeadroomText = Zh("距型号上限 23.2 °C", "23.2 °C below model limit");
        TemperatureIcon = "✓";
        FrequencyCurrentText = "4,860 MHz";
        FrequencyRangeText = Zh("物理核 4,752–5,038 MHz", "Physical cores 4,752–5,038 MHz");
        FrequencyFmaxText = Zh("FMax 仅为 5,225 MHz 上限", "FMax is only a 5,225 MHz limit");
        FrequencyIcon = "↔";
        PowerCurrentText = "120.4 W";
        PowerAverageText = Zh("30 秒平均 118.7 W", "30 s average 118.7 W");
        PowerPeakText = Zh("会话峰值 127.2 W", "Session peak 127.2 W");
        PowerIcon = "✓";
        VcoreCurrentText = "1.1450 V";
        CoRangeText = "CO -28 … -20";
        VcoreIcon = "○";
        ThermalConclusion = Zh(
            "稳定段平均温度仍有充足余量；没有把升级散热列为首要原因。",
            "The steady segment retains ample average thermal headroom; cooling upgrades are not the first suspected cause.");
        FrequencyConclusion = Zh(
            "轻载最高有效频率低于 FMax 上限 187 MHz；重载末段相对首段保持在 ±2%。",
            "Peak light-load effective frequency is 187 MHz below the FMax limit; the heavy-load ending remains within ±2% of its start.");
        CoConclusion = Zh(
            "当前逐核心布局属于“对齐至 -8”；这只描述相对激进度，不代表稳定性。",
            "The current per-core layout is aligned-to-minus-8; this describes relative aggressiveness, not stability.");
        ThermalEvidenceIcon = "✓";
        FrequencyEvidenceIcon = "↔";
        CoEvidenceIcon = "◎";
        HasResult = true;

        for (var index = 0; index < 120; index++)
        {
            var phase = index / 119d * Math.PI * 2;
            TemperatureSparkline.Add(69.8 + index * 0.012 + Math.Sin(phase) * 0.55);
            FrequencySparkline.Add(4_830 + Math.Sin(phase * 1.7) * 42);
            PowerSparkline.Add(117.5 + Math.Sin(phase * 1.3) * 3.8);
            VcoreSparkline.Add(1.142 + Math.Sin(phase * 1.9) * 0.012);
        }
        for (var core = 0; core < 8; core++)
        {
            Offsets.Add(new TuningCheckupOffsetRow(core, -20 - core));
            CoreBoost.Add(new TuningCheckupBoostRow(
                core,
                4_970 + core * 8,
                5_020 + core * 7,
                1_108_000 + core * 2_000,
                core == 3));
        }

        var now = new DateTimeOffset(2026, 8, 12, 3, 5, 0, TimeSpan.Zero);
        var current = CreateScreenshotReport(
            Guid.Parse("11111111-2222-3333-4444-555555555555"),
            now,
            steadySeconds: 200,
            compatible: true,
            steadyStateReached: true,
            averageTemperatureMilliCelsius: 70_800,
            averageFrequencyMhz: 4_860);
        var longReference = CreateScreenshotReport(
            Guid.Parse("22222222-3333-4444-5555-666666666666"),
            now.AddDays(-2),
            steadySeconds: 600,
            compatible: true,
            steadyStateReached: false,
            averageTemperatureMilliCelsius: 72_100,
            averageFrequencyMhz: 4_805);
        var incompatible = CreateScreenshotReport(
            Guid.Parse("33333333-4444-5555-6666-777777777777"),
            now.AddDays(-4),
            steadySeconds: 220,
            compatible: false,
            steadyStateReached: true,
            averageTemperatureMilliCelsius: 69_900,
            averageFrequencyMhz: 4_900);
        RebuildHistory([current, longReference, incompatible], current.ReportId);
    }

    private static TuningCheckupLocalReport CreateScreenshotReport(
        Guid reportId,
        DateTimeOffset completedAt,
        int steadySeconds,
        bool compatible,
        bool steadyStateReached,
        int averageTemperatureMilliCelsius,
        int averageFrequencyMhz)
    {
        var offsets = Enumerable.Range(0, 8).ToDictionary(core => core, core => -20 - core);
        var trends = Enumerable.Range(0, steadySeconds / 5)
            .Select(sequence => new TuningCheckupTrendPoint(
                "steady_load",
                sequence,
                (sequence + 1) * 5,
                10,
                averageTemperatureMilliCelsius + Round(Math.Sin(sequence / 6d) * 350),
                1_145_000 + Round(Math.Sin(sequence / 5d) * 5_000),
                119_000 + Round(Math.Sin(sequence / 7d) * 2_500),
                averageFrequencyMhz + Round(Math.Sin(sequence / 4d) * 35)))
            .ToArray();
        var stage = new TuningCheckupStageSummary(
            "steady_load",
            steadySeconds,
            trends.Sum(value => value.SampleCount),
            averageTemperatureMilliCelsius,
            averageTemperatureMilliCelsius + 1_300,
            1_145_000,
            119_000,
            127_200,
            averageFrequencyMhz,
            averageFrequencyMhz - 108,
            averageFrequencyMhz + 178);
        return new TuningCheckupLocalReport
        {
            ReportId = reportId,
            Identity = new TuningCheckupCompatibilityIdentity(
                "AMD Ryzen 7 9800X3D 8-Core Processor",
                new string('b', 64),
                new string('c', 64),
                new string(compatible ? 'd' : 'e', 64),
                $"{ProductInfo.TuningCheckupSchemaVersion}|2|0.5.0|" +
                WorkloadSuite + ":1"),
            StartedAtUtc = completedAt.AddSeconds(-(30 + 40 + 10 + steadySeconds)),
            CompletedAtUtc = completedAt,
            PhysicalCoreCount = 8,
            CcdCount = 1,
            StandardFmaxMhz = 5_225,
            MaximumOperatingTemperatureCelsius = 95,
            TemperatureReferenceRevision = "amd-product-page-verified-2026-08-12",
            ProfilePayloadSha256 = new string('f', 64),
            FmaxMhz = 5_225,
            Offsets = offsets,
            ArcaVersion = "0.5.0",
            TelemetrySchemaVersion = "2",
            WorkloadProfile = WorkloadSuite,
            WorkloadRevision = 1,
            WorkerCount = 16,
            MinimumActiveWorkers = 16,
            WorkloadHeartbeatCount = (10 + steadySeconds) * 2,
            TelemetrySampleIntervalMilliseconds = 500,
            ExpectedTelemetrySampleCount = (80 + steadySeconds) * 2,
            ValidTelemetrySampleCount = (80 + steadySeconds) * 2,
            AllWorkloadWorkersHealthy = true,
            Completed = true,
            ProtocolValid = true,
            ConfigurationUnchanged = true,
            SteadyStateReached = steadyStateReached,
            Stages = [stage],
            CoreBoost = Enumerable.Range(0, 8)
                .Select(core => new TuningCheckupCoreBoost(
                    core,
                    4_970 + core * 8,
                    5_020 + core * 7,
                    1_108_000 + core * 2_000,
                    core == 3))
                .ToArray(),
            Trend5Seconds = trends,
            Evidence = new TuningCheckupEvidence(
                TuningCheckupThermalEvidence.HeadroomAvailable,
                false,
                24.2,
                21.9,
                TuningCheckupFrequencyEvidence.Maintained,
                -187,
                -0.8,
                TuningCheckupCoAggressiveness.AlignedToMinus8,
                false),
        };
    }

    public event EventHandler? OpenTuningCurvesRequested;

    public Localizer L { get; }
    public AsyncCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public AsyncCommand RestartTelemetryCommand { get; }
    public AsyncCommand OpenTuningCurvesCommand { get; }
    public ObservableCollection<double> TemperatureSparkline { get; } = [];
    public ObservableCollection<double> FrequencySparkline { get; } = [];
    public ObservableCollection<double> PowerSparkline { get; } = [];
    public ObservableCollection<double> VcoreSparkline { get; } = [];
    public ObservableCollection<TuningCheckupOffsetRow> Offsets { get; } = [];
    public ObservableCollection<TuningCheckupBoostRow> CoreBoost { get; } = [];
    public ObservableCollection<TuningCheckupHistoryRow> History { get; } = [];
    public ObservableCollection<double> SelectedHistoryFrequency { get; } = [];
    public ObservableCollection<double> CompatibleHistoryFrequency { get; } = [];

    public TuningCheckupHistoryRow? SelectedHistory
    {
        get => _selectedHistory;
        set
        {
            if (!SetProperty(ref _selectedHistory, value))
                return;
            ApplyHistorySelection(value);
        }
    }

    public bool IsInitializing
    {
        get => _isInitializing;
        private set
        {
            if (!SetProperty(ref _isInitializing, value))
                return;
            RaiseCommandStates();
        }
    }

    public bool IsTelemetryAvailable
    {
        get => _isTelemetryAvailable;
        private set
        {
            if (!SetProperty(ref _isTelemetryAvailable, value))
                return;
            RaisePropertyChanged(nameof(CanStart));
            RaiseCommandStates();
        }
    }

    public bool IsTestRunning
    {
        get => _isTestRunning;
        private set
        {
            if (!SetProperty(ref _isTestRunning, value))
                return;
            RaisePropertyChanged(nameof(CanStart));
            RaiseCommandStates();
        }
    }

    public bool CanStart =>
        IsTelemetryAvailable && !IsInitializing && !IsTestRunning && !_disposed;
    public bool HasResult
    {
        get => _hasResult;
        private set => SetProperty(ref _hasResult, value);
    }

    public string StatusText { get => _statusText; private set => SetProperty(ref _statusText, value); }
    public string PhaseText { get => _phaseText; private set => SetProperty(ref _phaseText, value); }
    public string TemperatureCurrentText { get => _temperatureCurrentText; private set => SetProperty(ref _temperatureCurrentText, value); }
    public string TemperatureAverageText { get => _temperatureAverageText; private set => SetProperty(ref _temperatureAverageText, value); }
    public string TemperaturePeakText { get => _temperaturePeakText; private set => SetProperty(ref _temperaturePeakText, value); }
    public string TemperatureHeadroomText { get => _temperatureHeadroomText; private set => SetProperty(ref _temperatureHeadroomText, value); }
    public string TemperatureIcon { get => _temperatureIcon; private set => SetProperty(ref _temperatureIcon, value); }
    public string FrequencyCurrentText { get => _frequencyCurrentText; private set => SetProperty(ref _frequencyCurrentText, value); }
    public string FrequencyRangeText { get => _frequencyRangeText; private set => SetProperty(ref _frequencyRangeText, value); }
    public string FrequencyFmaxText { get => _frequencyFmaxText; private set => SetProperty(ref _frequencyFmaxText, value); }
    public string FrequencyIcon { get => _frequencyIcon; private set => SetProperty(ref _frequencyIcon, value); }
    public string PowerCurrentText { get => _powerCurrentText; private set => SetProperty(ref _powerCurrentText, value); }
    public string PowerAverageText { get => _powerAverageText; private set => SetProperty(ref _powerAverageText, value); }
    public string PowerPeakText { get => _powerPeakText; private set => SetProperty(ref _powerPeakText, value); }
    public string PowerIcon { get => _powerIcon; private set => SetProperty(ref _powerIcon, value); }
    public string VcoreCurrentText { get => _vcoreCurrentText; private set => SetProperty(ref _vcoreCurrentText, value); }
    public string CoRangeText { get => _coRangeText; private set => SetProperty(ref _coRangeText, value); }
    public string VcoreIcon { get => _vcoreIcon; private set => SetProperty(ref _vcoreIcon, value); }
    public string ThermalConclusion { get => _thermalConclusion; private set => SetProperty(ref _thermalConclusion, value); }
    public string FrequencyConclusion { get => _frequencyConclusion; private set => SetProperty(ref _frequencyConclusion, value); }
    public string CoConclusion { get => _coConclusion; private set => SetProperty(ref _coConclusion, value); }
    public string ThermalEvidenceIcon { get => _thermalEvidenceIcon; private set => SetProperty(ref _thermalEvidenceIcon, value); }
    public string FrequencyEvidenceIcon { get => _frequencyEvidenceIcon; private set => SetProperty(ref _frequencyEvidenceIcon, value); }
    public string CoEvidenceIcon { get => _coEvidenceIcon; private set => SetProperty(ref _coEvidenceIcon, value); }
    public string ComparisonText { get => _comparisonText; private set => SetProperty(ref _comparisonText, value); }
    public string TemperatureFootnote => Zh(
        "Tctl/Tdie。温度余量按本地型号资料计算。",
        "Tctl/Tdie. Headroom uses the local model catalog.");
    public string FrequencyFootnote => Zh(
        "物理核心取全部 SMT sibling 的最高活跃线程，再求平均/min/max。FMax 只是上限，不是保证频率。",
        "Each physical core uses the highest active SMT sibling, then mean/min/max are reported. FMax is a limit, not a guaranteed clock.");
    public string PowerFootnote => Zh(
        "CPU package power，不是插座功耗，也不是 PPT limit。",
        "CPU package power; this is neither wall power nor the PPT limit.");
    public string VcoreFootnote => Zh(
        "实际 Vcore 曲线；CO 不是固定毫伏值。此功能从不写入硬件。",
        "Actual Vcore curve; CO is not a fixed millivolt value. This feature never writes hardware.");

    public Task InitializeAsync() => TrackControlOperation(InitializeCoreAsync);

    private async Task InitializeCoreAsync()
    {
        IsInitializing = true;
        try
        {
            await AcquireActivityAsync(_lifetime.Token);
            var activityToken = ActivityToken;
            _context = await _host.CreateTuningCheckupContextAsync(activityToken);
            activityToken.ThrowIfCancellationRequested();
            PopulateOffsets(_context.Offsets);
            FrequencyFmaxText = Zh(
                $"FMax 上限 {_context.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz",
                $"FMax limit {_context.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz");
            await StartTelemetryCoreAsync(activityToken);
            activityToken.ThrowIfCancellationRequested();
            _profile = MainViewModel.GetTemperatureProfile(_context);
            await LoadHistoryAsync(activityToken);
            StatusText = _profile is null
                ? Zh(
                    "本地资料没有该型号的温度上限，温度结论将标为资料不足。",
                    "The local catalog has no temperature limit for this model. Thermal evidence will show insufficient reference.")
                : Zh("实时体检已就绪。", "Live checkup is ready.");
        }
        finally
        {
            IsInitializing = false;
        }
    }

    private async Task RunCheckupAsync()
    {
        var context = _context ?? throw new InvalidOperationException("Checkup context is unavailable.");
        if (!IsTelemetryAvailable)
            throw new InvalidOperationException("System telemetry must be restarted.");
        // Report insufficient memory before baseline observation and per-core probes.
        // The helper independently enforces the same limit at allocation time.
        var available = HeavyLoadController.AvailablePhysicalBytes();
        if (available < HeavyLoadController.MinimumAvailableBytes)
        {
            var gib = available / (1024d * 1024 * 1024);
            StatusText = Zh(
                $"可用物理内存约 {gib:F2} GiB，体检至少需要 2.5 GiB。请释放内存后重试。",
                $"About {gib:F2} GiB of physical memory is available. Free at least 2.5 GiB in total before starting the checkup.");
            return;
        }
        IsTestRunning = true;
        HasResult = false;
        CoreBoost.Clear();
        lock (_captureGate)
            _testCaptures.Clear();
        CancellationTokenSource? testCancellation = null;
        var token = default(CancellationToken);
        try
        {
            testCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                _lifetime.Token,
                ActivityToken);
            lock (_testCancellationGate)
            {
                if (_testCancellation is not null)
                {
                    throw new InvalidOperationException(
                        "A checkup cancellation epoch already exists.");
                }
                _testCancellation = testCancellation;
                Volatile.Write(ref _thermalStop, 0);
            }
            token = testCancellation.Token;
            var startedAt = DateTimeOffset.UtcNow;
            var initialState = await MainViewModel.ReadTuningCheckupHardwareStateAsync(
                context,
                token);
            PopulateOffsets(initialState.Offsets);
            FrequencyFmaxText = Zh(
                $"FMax 上限 {initialState.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz",
                $"FMax limit {initialState.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz");
            var configurationHash = ComputeConfigurationHash(initialState);
            var boostResults = new List<TuningCheckupCoreBoost>();
            var boostTrend = new List<TuningCheckupTrendPoint>();
            IReadOnlyList<TuningCheckupTrendPoint>? baselineTrend = null;
            IReadOnlyList<TuningCheckupTrendPoint>? warmupTrend = null;
            IReadOnlyList<TuningCheckupTrendPoint>? steadyTrend = null;
            IReadOnlyList<CapturedTelemetry>? baselineRaw = null;
            IReadOnlyList<CapturedTelemetry>? boostRaw = null;
            IReadOnlyList<CapturedTelemetry>? warmupRaw = null;
            IReadOnlyList<CapturedTelemetry>? steadyRaw = null;
            var boostDuration = 0;
            var steadyDuration = 0;
            var steadyReached = false;
            StatusText = Zh(
                "测试前观察：请暂时不要启动其它负载。",
                "Pre-test observation: avoid starting other workloads.");
            var baselineStart = SetPhase(TuningCheckupPhase.BaselineObservation);
            var baselineEnd = PhaseDeadline(
                baselineStart,
                TuningCheckupAnalysis.BaselineObservationSeconds);
            await WaitUntilMonotonicAsync(baselineEnd, token);
            baselineRaw = CapturesBetween(
                TuningCheckupPhase.BaselineObservation,
                baselineStart,
                baselineEnd);
            baselineTrend = BuildFixedTrends(
                "baseline_observation",
                baselineRaw,
                baselineStart,
                TuningCheckupAnalysis.BaselineObservationSeconds);

            var allBoostRaw = new List<CapturedTelemetry>();
            foreach (var core in context.PhysicalTopology.Keys.Order())
            {
                var target = context.PhysicalTopology[core][0];
                TuningCheckupCoreBoost? result = null;
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    StatusText = Zh(
                        $"轻载 Boost 探测：核心 {core}，第 {attempt + 1} 次。",
                        $"Light boost probe: core {core}, attempt {attempt + 1}.");
                    await using var probe = new BoostProbeController(
                        context.WorkloadHelperPath,
                        target,
                        context.DotnetRoot);
                    _boostProbe = probe;
                    await probe.StartAsync(token);
                    var attemptStart = SetPhase(TuningCheckupPhase.BoostProbe);
                    await WaitMonotonicAsync(
                        TimeSpan.FromSeconds(TuningCheckupAnalysis.BoostWarmupSeconds),
                        token);
                    var measurementStart = Stopwatch.GetTimestamp();
                    await WaitMonotonicAsync(
                        TimeSpan.FromSeconds(TuningCheckupAnalysis.BoostMeasurementSeconds),
                        token);
                    var attemptEnd = Stopwatch.GetTimestamp();
                    if (ReferenceEquals(
                            Interlocked.CompareExchange(ref _boostProbe, null, probe),
                            probe))
                    {
                        await probe.StopAsync(CancellationToken.None);
                    }
                    else
                    {
                        // Failure cleanup claimed this controller. DisposeAsync
                        // shares its in-flight cleanup task and therefore waits
                        // for the process/job boundary without a second stop.
                        await probe.DisposeAsync();
                    }
                    var attemptRaw = CapturesBetween(
                        TuningCheckupPhase.BoostProbe,
                        attemptStart,
                        attemptEnd);
                    var measured = attemptRaw
                        .Where(value => value.StopwatchTimestamp >= measurementStart)
                        .ToArray();
                    if (measured.Length < 5)
                        throw new InvalidDataException("boost_probe_v1 telemetry coverage is insufficient.");
                    var testedValues = measured
                        .Select(value => value.Physical.EffectiveFrequencyByCoreMhz[core])
                        .ToArray();
                    var pollutionThreshold = Math.Max(1_000d, testedValues.Average() * 0.35d);
                    var pollutedSamples = measured.Count(value =>
                        value.Physical.EffectiveFrequencyByCoreMhz.Any(pair =>
                            pair.Key != core && pair.Value >= pollutionThreshold));
                    var polluted = pollutedSamples > measured.Length * 0.20d;
                    result = new TuningCheckupCoreBoost(
                        core,
                        Round(testedValues.Average()),
                        Round(testedValues.Max()),
                        Round(measured.Average(value => value.Observation.VcoreMicrovolts)),
                        polluted && attempt == 1);
                    allBoostRaw.AddRange(attemptRaw);
                    boostTrend.Add(AggregateTrendPoint(
                        "boost_probe",
                        boostTrend.Count,
                        (boostTrend.Count + 1) * 5,
                        attemptRaw));
                    boostDuration += 5;
                    if (!polluted || attempt == 1)
                        break;
                }
                if (result is null)
                    throw new InvalidDataException("boost_probe_v1 produced no result.");
                boostResults.Add(result);
                CoreBoost.Add(new TuningCheckupBoostRow(
                    result.CoreIndex,
                    result.AverageEffectiveFrequencyMhz,
                    result.PeakEffectiveFrequencyMhz,
                    result.AverageVcoreMicrovolts,
                    result.BackgroundLoadUncertain));
            }
            boostRaw = allBoostRaw;

            SetPhase(TuningCheckupPhase.Idle);
            Volatile.Write(ref _latestHeavyProgress, null);
            _workloadHeartbeatCount = 0;
            _minimumSteadyActiveWorkers = int.MaxValue;
            _steadyWorkersHealthy = 1;
            var workload = new HeavyLoadController(
                context.WorkloadHelperPath,
                context.LogicalProcessors,
                dotnetRoot: context.DotnetRoot);
            _heavyWorkload = workload;
            workload.ProgressUpdated += HeavyProgressUpdated;
            await workload.StartAsync(token);
            var warmupStart = SetPhase(TuningCheckupPhase.HeavyWarmup);
            StatusText = Zh(
                "重负载四级预热：25% / 50% / 75% / 100%。",
                "Four-level heavy warmup: 25% / 50% / 75% / 100%.");
            var warmupEnd = PhaseDeadline(
                warmupStart,
                TuningCheckupAnalysis.HeavyWarmupSeconds);
            await WaitForWorkloadDeadlineAsync(workload, warmupEnd, token);
            SetPhase(TuningCheckupPhase.Idle);
            warmupRaw = CapturesBetween(
                TuningCheckupPhase.HeavyWarmup,
                warmupStart,
                warmupEnd);
            warmupTrend = BuildFixedTrends(
                "heavy_warmup",
                warmupRaw,
                warmupStart,
                TuningCheckupAnalysis.HeavyWarmupSeconds);

            // The workload contract is exactly ten seconds. A very
            // small scheduler grace is outside all report phases; a helper
            // that still has not entered Steady is a protocol failure.
            await WaitForHeavySteadyAsync(workload, token);

            var steadyStart = SetPhase(TuningCheckupPhase.SteadyLoad);
            var consecutiveStable = 0;
            StatusText = Zh(
                "重负载稳态观察：至少 180 秒，最多 600 秒。",
                "Heavy steady-state observation: 180 to 600 seconds.");
            while (steadyDuration < TuningCheckupAnalysis.MaximumSteadySeconds)
            {
                steadyDuration += TuningCheckupAnalysis.StabilityCheckIntervalSeconds;
                await WaitForWorkloadDeadlineAsync(
                    workload,
                    PhaseDeadline(steadyStart, steadyDuration),
                    token);
                PhaseText = Zh(
                    $"重负载 {steadyDuration} / {TuningCheckupAnalysis.MaximumSteadySeconds} 秒",
                    $"Heavy load {steadyDuration} / {TuningCheckupAnalysis.MaximumSteadySeconds} s");
                if (steadyDuration < TuningCheckupAnalysis.MinimumSteadySeconds)
                    continue;
                var currentRaw = CapturesBetween(
                    TuningCheckupPhase.SteadyLoad,
                    steadyStart,
                    PhaseDeadline(steadyStart, steadyDuration));
                var currentTrends = BuildFixedTrends(
                    "steady_load",
                    currentRaw,
                    steadyStart,
                    steadyDuration);
                var stability = EvaluateTrendStability(
                    currentTrends,
                    currentRaw,
                    steadyStart,
                    steadyDuration,
                    context.LogicalProcessors.Count);
                consecutiveStable = stability ? consecutiveStable + 1 : 0;
                if (consecutiveStable >= TuningCheckupAnalysis.RequiredConsecutiveStableChecks)
                {
                    steadyReached = true;
                    break;
                }
            }
            SetPhase(TuningCheckupPhase.Idle);
            steadyRaw = CapturesBetween(
                TuningCheckupPhase.SteadyLoad,
                steadyStart,
                PhaseDeadline(steadyStart, steadyDuration));
            steadyTrend = BuildFixedTrends(
                "steady_load",
                steadyRaw,
                steadyStart,
                steadyDuration);
            workload.ProgressUpdated -= HeavyProgressUpdated;
            if (ReferenceEquals(
                    Interlocked.CompareExchange(ref _heavyWorkload, null, workload),
                    workload))
            {
                await workload.StopAsync(CancellationToken.None);
            }
            await workload.DisposeAsync();

            var finalState = await MainViewModel.ReadTuningCheckupHardwareStateAsync(
                context,
                token);
            var completedAt = DateTimeOffset.UtcNow;
            var configurationUnchanged =
                finalState.FmaxMhz == initialState.FmaxMhz &&
                SameOffsets(finalState.Offsets, initialState.Offsets);
            var profileIdentity = _profile is null
                ? MainViewModel.MissingTuningCheckupProfileIdentity(context.StandardFmaxMhz)
                : (_profile.TemperatureReferenceRevision, _profile.PayloadSha256);
            var stages = new[]
            {
                Summarize("baseline_observation", 30, baselineRaw, baselineTrend),
                Summarize("boost_probe", boostDuration, boostRaw, boostTrend),
                Summarize("heavy_warmup", 10, warmupRaw, warmupTrend),
                Summarize("steady_load", steadyDuration, steadyRaw, steadyTrend),
            };
            var evidence = CreateEvidence(
                stages[3],
                steadyTrend,
                boostResults,
                initialState,
                context.AlignedOffsets,
                context.AlignedMinus8Offsets);
            ApplyEvidence(evidence, boostResults.Any(value => value.BackgroundLoadUncertain));
            if (!steadyReached)
                ApplyIncompleteSteadyEvidence(evidence, stages[3], boostResults);
            var expectedTelemetrySamples = checked(
                (TuningCheckupAnalysis.BaselineObservationSeconds + boostDuration +
                 TuningCheckupAnalysis.HeavyWarmupSeconds + steadyDuration) *
                1_000 / TelemetryIntervalMilliseconds);
            var validTelemetrySamples = checked(
                baselineTrend.Sum(value => value.SampleCount) +
                boostTrend.Sum(value => value.SampleCount) +
                warmupTrend.Sum(value => value.SampleCount) +
                steadyTrend.Sum(value => value.SampleCount));
            var report = new TuningCheckupLocalReport
            {
                ReportId = Guid.NewGuid(),
                Identity = new TuningCheckupCompatibilityIdentity(
                    context.CpuModel,
                    context.EnvironmentId,
                    context.TopologyHash,
                    configurationHash,
                    $"{ProductInfo.TuningCheckupSchemaVersion}|2|{context.ArcaVersion}|" +
                    WorkloadSuite + ":1"),
                StartedAtUtc = startedAt,
                CompletedAtUtc = completedAt,
                PhysicalCoreCount = context.PhysicalCoreCount,
                CcdCount = context.CcdCount,
                StandardFmaxMhz = context.StandardFmaxMhz,
                MaximumOperatingTemperatureCelsius =
                    _profile?.MaximumOperatingTemperatureCelsius,
                TemperatureReferenceRevision = profileIdentity.Item1,
                ProfilePayloadSha256 = profileIdentity.Item2,
                FmaxMhz = initialState.FmaxMhz,
                Offsets = new SortedDictionary<int, int>(
                    initialState.Offsets.ToDictionary(value => value.Key, value => value.Value)),
                ArcaVersion = context.ArcaVersion,
                TelemetrySchemaVersion = ProductInfo.SystemTelemetrySchemaVersion,
                WorkloadProfile = WorkloadSuite,
                WorkloadRevision = 1,
                WorkerCount = context.LogicalProcessors.Count,
                MinimumActiveWorkers = _minimumSteadyActiveWorkers == int.MaxValue
                    ? 0
                    : _minimumSteadyActiveWorkers,
                WorkloadHeartbeatCount = Volatile.Read(ref _workloadHeartbeatCount),
                TelemetrySampleIntervalMilliseconds = TelemetryIntervalMilliseconds,
                ExpectedTelemetrySampleCount = expectedTelemetrySamples,
                ValidTelemetrySampleCount = validTelemetrySamples,
                AllWorkloadWorkersHealthy = HasRequiredWorkloadEvidence(
                    context.LogicalProcessors.Count,
                    steadyDuration),
                Completed = true,
                ProtocolValid = IsTelemetryAvailable,
                ConfigurationUnchanged = configurationUnchanged,
                SteadyStateReached = steadyReached,
                Stages = stages,
                CoreBoost = boostResults,
                Trend5Seconds = baselineTrend
                    .Concat(boostTrend)
                    .Concat(warmupTrend)
                    .Concat(steadyTrend)
                    .ToArray(),
                Evidence = evidence,
            };
            report = CheckupReview.Evaluate(report);
            if (steadyReached && !report.SteadyStateReached)
                ApplyIncompleteSteadyEvidence(evidence, stages[3], boostResults);
            await _host.SaveTuningCheckupReportAsync(report, CancellationToken.None);
            HasResult = true;
            await UpdateComparisonAsync(report, CancellationToken.None);
            StatusText = report.ReviewResult switch
            {
                "verified" => Zh("已保存报告，稳态和采样覆盖率复核通过。", "Report saved. Stability and coverage verified."),
                "no_temperature_reference" => Zh("达到稳态。缺少温度参考，本次不作为基线。", "Steady state reached. Missing temperature reference excludes this run from baseline use."),
                "configuration_changed" => Zh("检测到设置变化，本次不作为基线。", "Configuration changed. Report excluded from baseline use."),
                "incomplete_coverage" => Zh("心跳或遥测覆盖不足，本次不作为基线。", "Insufficient worker or telemetry coverage. Report excluded from baseline use."),
                _ => Zh("未通过稳态复核。报告已保存在本机，不作为基线。", "Steady state unverified. Report saved and excluded from baseline use."),
            };
            SetPhase(TuningCheckupPhase.Completed);
        }
        catch (OperationCanceledException) when (
            testCancellation is not null && token.IsCancellationRequested)
        {
            var telemetryFailed = Volatile.Read(ref _telemetryFaulted) != 0;
            SetPhase(!telemetryFailed
                ? TuningCheckupPhase.Canceled
                : TuningCheckupPhase.Failed);
            StatusText = Volatile.Read(ref _thermalStop) != 0
                ? Zh("已达到型号温度上限，体检已停止。请检查散热，待温度下降后再试。",
                    "The checkup stopped at the model temperature limit. Check cooling and let the CPU cool before retrying.")
                : !telemetryFailed
                ? Zh("体检已停止，未生成报告。", "Checkup stopped; no report was created.")
                : Zh(
                    "遥测已断开，负载已清理。请重新启动遥测后重新开始体检。",
                    "Telemetry disconnected and the workload was cleaned up. Restart telemetry and begin a new checkup.");
        }
        finally
        {
            try
            {
                await StopActiveWorkloadsAsync();
            }
            finally
            {
                lock (_testCancellationGate)
                {
                    if (ReferenceEquals(_testCancellation, testCancellation))
                        _testCancellation = null;
                }
                testCancellation?.Dispose();
                IsTestRunning = false;
                if (IsTelemetryAvailable && (TuningCheckupPhase)_phase is not TuningCheckupPhase.Completed)
                    SetPhase(TuningCheckupPhase.Idle);
            }
        }
    }

    private Task StartTrackedCheckupAsync()
    {
        lock (_activeRunGate)
        {
            if (!_activeRunTask.IsCompleted)
                return _activeRunTask;
            _activeRunTask = RunCheckupAsync();
            return _activeRunTask;
        }
    }

    private async Task StartTelemetryCoreAsync(CancellationToken cancellationToken)
    {
        var context = _context ?? throw new InvalidOperationException("Checkup context is unavailable.");
        var runtimeGeneration = Volatile.Read(ref _activityGeneration);
        lock (_captureGate)
            _liveCaptures.Clear();
        _sessionTemperaturePeakMilliCelsius = int.MinValue;
        _sessionPowerPeakMilliwatts = 0;
        ClearSparklines();
        _streamCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetime.Token,
            cancellationToken);
        var targets = context.PhysicalTopology.Values.SelectMany(value => value).ToArray();
        _telemetry = new ArcaSystemTelemetryProvider(
            context.ArcaPath,
            targets,
            context.DotnetRoot);
        await _telemetry.StartAsync(_streamCancellation.Token);
        Volatile.Write(ref _telemetryFaulted, 0);
        await RunOnUiAsync(() =>
        {
            if (IsCurrentUiEpoch(runtimeGeneration))
                IsTelemetryAvailable = true;
        });
        SetPhase(TuningCheckupPhase.Idle);
        _telemetryTask = ConsumeTelemetryAsync(
            _telemetry,
            runtimeGeneration,
            _streamCancellation.Token);
    }

    private async Task ConsumeTelemetryAsync(
        ArcaSystemTelemetryProvider provider,
        long runtimeGeneration,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var sample = await provider.ReadAsync(cancellationToken);
                if (AtTemperatureLimit(sample.CpuTemperatureCelsius, _profile?.MaximumOperatingTemperatureCelsius))
                {
                    lock (_testCancellationGate)
                    {
                        if (_testCancellation is { IsCancellationRequested: false } active)
                        {
                            Volatile.Write(ref _thermalStop, 1);
                            active.Cancel();
                        }
                    }
                }
                var context = _context ?? throw new InvalidOperationException("Checkup context disappeared.");
                var physical = TuningCheckupAnalysis.AggregatePhysicalCores(
                    sample,
                    context.PhysicalTopology);
                var phase = (TuningCheckupPhase)Volatile.Read(ref _phase);
                var workersHealthy = phase != TuningCheckupPhase.SteadyLoad ||
                                     IsSteadyWorkerStateHealthy(context.LogicalProcessors.Count);
                var observation = TuningCheckupAnalysis.CreateObservation(
                    phase,
                    sample,
                    physical,
                    workersHealthy);
                var captured = new CapturedTelemetry(
                    Stopwatch.GetTimestamp(),
                    observation,
                    physical);
                lock (_captureGate)
                {
                    _liveCaptures.Add(captured);
                    if (_liveCaptures.Count > 1_440)
                        _liveCaptures.RemoveRange(0, _liveCaptures.Count - 1_440);
                    if (phase is TuningCheckupPhase.BaselineObservation or
                        TuningCheckupPhase.BoostProbe or
                        TuningCheckupPhase.HeavyWarmup or
                        TuningCheckupPhase.SteadyLoad)
                    {
                        _testCaptures.Add(captured);
                    }
                }
                _uiContext.Post(_ =>
                {
                    if (IsCurrentUiEpoch(runtimeGeneration))
                        ApplyLiveTelemetry(captured);
                }, null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Volatile.Write(ref _telemetryFaulted, 1);
            CancelActiveTest();
            _uiContext.Post(_ =>
            {
                if (!IsCurrentUiEpoch(runtimeGeneration))
                    return;
                IsTelemetryAvailable = false;
                StatusText = Zh(
                    $"遥测断开：{exception.Message}。负载正在清理；必须重新启动遥测并重新开始体检。",
                    $"Telemetry disconnected: {exception.Message}. The workload is being cleaned up; restart telemetry and begin again.");
                SetPhase(TuningCheckupPhase.Failed);
            }, null);
            _failureCleanupTask = CleanupAfterTelemetryFailureAsync(provider);
            _ = ObserveFailureCleanupAsync(_failureCleanupTask, runtimeGeneration);
        }
    }

    private async Task CleanupAfterTelemetryFailureAsync(
        ArcaSystemTelemetryProvider provider)
    {
        await _runtimeGate.WaitAsync();
        Exception? cleanupError = null;
        try
        {
            CancelActiveTest();
            try
            {
                await StopActiveWorkloadsAsync();
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
            if (!ReferenceEquals(_telemetry, provider))
            {
                if (cleanupError is not null)
                    throw cleanupError;
                return;
            }
            var streamCancellation = _streamCancellation;
            _streamCancellation = null;
            streamCancellation?.Cancel();
            _telemetry = null;
            try
            {
                await provider.DisposeAsync();
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
            streamCancellation?.Dispose();
            _telemetryTask = null;
            if (cleanupError is not null)
                throw cleanupError;
        }
        finally
        {
            _runtimeGate.Release();
        }
    }

    private async Task ObserveFailureCleanupAsync(Task cleanup, long runtimeGeneration)
    {
        try
        {
            await cleanup;
        }
        catch (Exception exception)
        {
            _uiContext.Post(_ =>
            {
                if (!IsCurrentUiEpoch(runtimeGeneration))
                    return;
                StatusText = Zh(
                    $"遥测失败后的进程清理未完整结束：{exception.Message}",
                    $"Process cleanup after telemetry failure did not finish cleanly: {exception.Message}");
            }, null);
        }
    }

    private void ApplyLiveTelemetry(CapturedTelemetry captured)
    {
        var observation = captured.Observation;
        CapturedTelemetry[] recent;
        lock (_captureGate)
        {
            var cutoff = captured.StopwatchTimestamp - (long)(30 * Stopwatch.Frequency);
            recent = _liveCaptures.Where(value => value.StopwatchTimestamp >= cutoff).ToArray();
        }
        _sessionTemperaturePeakMilliCelsius = Math.Max(
            _sessionTemperaturePeakMilliCelsius,
            observation.TemperatureMilliCelsius);
        _sessionPowerPeakMilliwatts = Math.Max(
            _sessionPowerPeakMilliwatts,
            observation.PackagePowerMilliwatts);
        TemperatureCurrentText = $"{(observation.TemperatureMilliCelsius / 1_000d):F1} °C";
        TemperatureAverageText = Zh(
            $"30 秒平均 {(recent.Average(value => value.Observation.TemperatureMilliCelsius) / 1_000d):F1} °C",
            $"30 s average {(recent.Average(value => value.Observation.TemperatureMilliCelsius) / 1_000d):F1} °C");
        var peak = _sessionTemperaturePeakMilliCelsius / 1_000d;
        TemperaturePeakText = Zh($"会话峰值 {peak:F1} °C", $"Session peak {peak:F1} °C");
        if (_profile?.MaximumOperatingTemperatureCelsius is { } limit)
        {
            var headroom = limit - observation.TemperatureMilliCelsius / 1_000d;
            TemperatureHeadroomText = Zh($"距型号上限 {headroom:F1} °C", $"Model-limit headroom {headroom:F1} °C");
            TemperatureIcon = headroom <= 2 ? "▲" : headroom < 10 ? "●" : "✓";
        }
        else
        {
            TemperatureHeadroomText = Zh("型号上限资料不足", "Model limit unavailable");
            TemperatureIcon = "?";
        }
        FrequencyCurrentText = $"{observation.AverageEffectiveFrequencyMhz} MHz";
        FrequencyRangeText = $"min {observation.MinimumEffectiveFrequencyMhz} / max {observation.MaximumEffectiveFrequencyMhz} MHz";
        FrequencyIcon = "●";
        PowerCurrentText = $"{(observation.PackagePowerMilliwatts / 1_000d):F1} W";
        PowerAverageText = Zh(
            $"30 秒平均 {(recent.Average(value => value.Observation.PackagePowerMilliwatts) / 1_000d):F1} W",
            $"30 s average {(recent.Average(value => value.Observation.PackagePowerMilliwatts) / 1_000d):F1} W");
        PowerPeakText = Zh(
            $"会话峰值 {_sessionPowerPeakMilliwatts / 1_000d:F1} W",
            $"Session peak {_sessionPowerPeakMilliwatts / 1_000d:F1} W");
        PowerIcon = "●";
        VcoreCurrentText = $"{(observation.VcoreMicrovolts / 1_000_000d):F4} V";
        VcoreIcon = "●";
        AppendSparkline(TemperatureSparkline, observation.TemperatureMilliCelsius / 1_000d);
        AppendSparkline(FrequencySparkline, observation.AverageEffectiveFrequencyMhz);
        AppendSparkline(PowerSparkline, observation.PackagePowerMilliwatts / 1_000d);
        AppendSparkline(VcoreSparkline, observation.VcoreMicrovolts / 1_000_000d);
    }

    private async Task RestartTelemetryCoreAsync()
    {
        IsInitializing = true;
        try
        {
            await StopRuntimeCoreAsync();
            await ReleaseActivityAsync();
            await AcquireActivityAsync(_lifetime.Token);
            lock (_captureGate)
            {
                _liveCaptures.Clear();
                _testCaptures.Clear();
            }
            ClearSparklines();
            await StartTelemetryCoreAsync(ActivityToken);
            StatusText = Zh(
                "已启动新的遥测进程；旧会话 epoch 已丢弃，请重新开始体检。",
                "A new telemetry process is running; the previous session epoch was discarded. Begin the checkup again.");
        }
        finally
        {
            IsInitializing = false;
        }
    }

    internal Task HandleSystemResumeAsync() =>
        TrackControlOperation(HandleSystemResumeCoreAsync);

    private async Task HandleSystemResumeCoreAsync()
    {
        if (_disposed)
            return;
        var runtimeGeneration = Volatile.Read(ref _activityGeneration);
        Volatile.Write(ref _telemetryFaulted, 1);
        await StopRuntimeCoreAsync();
        _uiContext.Post(_ =>
        {
            if (!IsCurrentUiEpoch(runtimeGeneration))
                return;
            StatusText = Zh(
                "Windows 已从睡眠恢复。旧遥测 epoch 和未完成体检已丢弃；请点击“重启遥测”后重新开始。",
                "Windows resumed from sleep. The previous telemetry epoch and unfinished checkup were discarded; restart telemetry and begin again.");
            SetPhase(TuningCheckupPhase.Failed);
        }, null);
    }

    private async Task AcquireActivityAsync(CancellationToken cancellationToken)
    {
        if (_activityLease is not null || _activityCancellation is not null)
            throw new InvalidOperationException("A Tuning Checkup activity is already owned.");
        var activityCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            _lifetime.Token,
            cancellationToken);
        var generation = Interlocked.Increment(ref _activityGeneration);
        _activityCancellation = activityCancellation;
        try
        {
            _activityLease = await _host.BeginTuningCheckupActivityAsync(
                () => StopFromOwnerAsync(generation, activityCancellation),
                activityCancellation.Token);
            activityCancellation.Token.ThrowIfCancellationRequested();
        }
        catch
        {
            var failedLease = _activityLease;
            _activityLease = null;
            if (failedLease is not null)
                await failedLease.DisposeAsync();
            if (ReferenceEquals(_activityCancellation, activityCancellation))
                _activityCancellation = null;
            activityCancellation.Dispose();
            throw;
        }
    }

    private async ValueTask StopFromOwnerAsync(
        long generation,
        CancellationTokenSource activityCancellation)
    {
        activityCancellation.Cancel();
        await StopRuntimeCoreAsync();
        if (generation != Volatile.Read(ref _activityGeneration))
            return;
        _uiContext.Post(_ =>
        {
            if (!IsCurrentUiEpoch(generation))
                return;
            StatusText = Zh(
                "另一个硬件遥测或调校功能已启动；本窗口的遥测已安全停止。",
                "Another hardware telemetry or tuning operation started; this window's telemetry stopped safely.");
        }, null);
    }

    private CancellationToken ActivityToken =>
        _activityCancellation?.Token ??
        throw new InvalidOperationException("Tuning Checkup does not own hardware telemetry.");

    private async Task ReleaseActivityAsync()
    {
        var lease = _activityLease;
        _activityLease = null;
        if (lease is not null)
            await lease.DisposeAsync();
        var activityCancellation = _activityCancellation;
        _activityCancellation = null;
        activityCancellation?.Dispose();
    }

    private async Task StopRuntimeCoreAsync()
    {
        var runtimeGeneration = Volatile.Read(ref _activityGeneration);
        await _runtimeGate.WaitAsync();
        Exception? cleanupError = null;
        try
        {
            CancelActiveTest();
            try
            {
                await StopActiveWorkloadsAsync();
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
            var streamCancellation = _streamCancellation;
            _streamCancellation = null;
            streamCancellation?.Cancel();
            var telemetry = _telemetry;
            _telemetry = null;
            if (telemetry is not null)
            {
                try
                {
                    await telemetry.DisposeAsync();
                }
                catch (Exception exception)
                {
                    cleanupError ??= exception;
                }
            }
            var telemetryTask = _telemetryTask;
            _telemetryTask = null;
            if (telemetryTask is not null)
            {
                try
                {
                    await telemetryTask;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception exception)
                {
                    cleanupError ??= exception;
                }
            }
            streamCancellation?.Dispose();
            await RunOnUiAsync(() =>
            {
                if (IsCurrentUiEpoch(runtimeGeneration))
                    IsTelemetryAvailable = false;
            });
            if (cleanupError is not null)
                throw cleanupError;
        }
        finally
        {
            _runtimeGate.Release();
        }
    }

    private async Task StopActiveWorkloadsAsync()
    {
        Exception? cleanupError = null;
        var boost = Interlocked.Exchange(ref _boostProbe, null);
        if (boost is not null)
        {
            try
            {
                await boost.DisposeAsync();
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
        }
        var heavy = Interlocked.Exchange(ref _heavyWorkload, null);
        if (heavy is not null)
        {
            heavy.ProgressUpdated -= HeavyProgressUpdated;
            try
            {
                await heavy.DisposeAsync();
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        if (cleanupError is not null)
            throw cleanupError;
    }

    private void HeavyProgressUpdated(HeavyWorkloadProgress progress)
    {
        Volatile.Write(ref _latestHeavyProgress, progress);
        var phase = (TuningCheckupPhase)Volatile.Read(ref _phase);
        if (phase is TuningCheckupPhase.HeavyWarmup or TuningCheckupPhase.SteadyLoad)
            Interlocked.Increment(ref _workloadHeartbeatCount);
        if (phase == TuningCheckupPhase.SteadyLoad)
        {
            InterlockedExtensions.Min(ref _minimumSteadyActiveWorkers, progress.ActiveWorkerCount);
            if (progress.ActiveWorkerCount != progress.WorkerCount)
                Volatile.Write(ref _steadyWorkersHealthy, 0);
        }
    }

    private bool IsSteadyWorkerStateHealthy(int expectedWorkers) =>
        Volatile.Read(ref _latestHeavyProgress) is { } progress &&
        progress.WorkerCount == expectedWorkers &&
        progress.ActiveWorkerCount == expectedWorkers &&
        _heavyWorkload?.IsRunning == true;

    private async Task WaitForHeavySteadyAsync(
        HeavyLoadController workload,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        while (Volatile.Read(ref _latestHeavyProgress)?.Phase != HeavyWorkloadPhase.Steady)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await EnsureWorkloadAliveAsync(workload);
            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromSeconds(1))
            {
                throw new InvalidDataException(
                    "render_stability_v1 did not enter steady state at its 10-second boundary.");
            }
            await Task.Delay(50, cancellationToken);
        }
        await EnsureWorkloadAliveAsync(workload);
    }

    private static async Task WaitForWorkloadDeadlineAsync(
        HeavyLoadController workload,
        long deadline,
        CancellationToken cancellationToken)
    {
        while (Stopwatch.GetTimestamp() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await EnsureWorkloadAliveAsync(workload);
            var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            await Task.Delay(
                remaining > TimeSpan.FromMilliseconds(100)
                    ? TimeSpan.FromMilliseconds(100)
                    : remaining,
                cancellationToken);
        }
        await EnsureWorkloadAliveAsync(workload);
    }

    private static async Task EnsureWorkloadAliveAsync(HeavyLoadController workload)
    {
        if (workload.Completion.IsCompleted)
        {
            await workload.Completion;
            throw new BackendException("render_stability_v1 stopped before the report phase ended.");
        }
        if (!workload.IsRunning)
            throw new BackendException("render_stability_v1 heartbeat or worker state is invalid.");
    }

    private static async Task WaitMonotonicAsync(
        TimeSpan duration,
        CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < duration)
        {
            var remaining = duration - Stopwatch.GetElapsedTime(start);
            await Task.Delay(
                remaining > TimeSpan.FromMilliseconds(100)
                    ? TimeSpan.FromMilliseconds(100)
                    : remaining,
                cancellationToken);
        }
    }

    private static async Task WaitUntilMonotonicAsync(
        long deadline,
        CancellationToken cancellationToken)
    {
        while (Stopwatch.GetTimestamp() < deadline)
        {
            var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            await Task.Delay(
                remaining > TimeSpan.FromMilliseconds(100)
                    ? TimeSpan.FromMilliseconds(100)
                    : remaining,
                cancellationToken);
        }
    }

    private static long PhaseDeadline(long start, int elapsedSeconds) => checked(
        start + (long)(elapsedSeconds * (double)Stopwatch.Frequency));

    private long SetPhase(TuningCheckupPhase phase)
    {
        Volatile.Write(ref _phase, (int)phase);
        var timestamp = Stopwatch.GetTimestamp();
        var runtimeGeneration = Volatile.Read(ref _activityGeneration);
        _uiContext.Post(_ =>
        {
            if (IsCurrentUiEpoch(runtimeGeneration))
                PhaseText = PhaseLabel(phase);
        }, null);
        return timestamp;
    }

    private bool IsCurrentUiEpoch(long runtimeGeneration) =>
        !_disposed && runtimeGeneration == Volatile.Read(ref _activityGeneration);

    private Task RunOnUiAsync(Action action)
    {
        if (ReferenceEquals(SynchronizationContext.Current, _uiContext))
        {
            action();
            return Task.CompletedTask;
        }

        var completion = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _uiContext.Post(_ =>
        {
            try
            {
                action();
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }, null);
        return completion.Task;
    }

    private CapturedTelemetry[] CapturesForPhase(
        TuningCheckupPhase phase,
        long start) =>
        CapturesBetween(phase, start, Stopwatch.GetTimestamp());

    private CapturedTelemetry[] CapturesBetween(
        TuningCheckupPhase phase,
        long start,
        long end)
    {
        lock (_captureGate)
        {
            return _testCaptures.Where(value =>
                    value.Observation.Phase == phase &&
                    value.StopwatchTimestamp >= start &&
                    value.StopwatchTimestamp < end)
                .OrderBy(value => value.StopwatchTimestamp)
                .ToArray();
        }
    }

    private static List<TuningCheckupTrendPoint> BuildFixedTrends(
        string phase,
        IReadOnlyList<CapturedTelemetry> captures,
        long phaseStart,
        int durationSeconds)
    {
        if (durationSeconds <= 0 || durationSeconds % 5 != 0)
            throw new InvalidDataException("A report phase duration is invalid.");
        var result = new List<TuningCheckupTrendPoint>(durationSeconds / 5);
        for (var sequence = 0; sequence < durationSeconds / 5; sequence++)
        {
            var from = phaseStart + (long)(sequence * 5d * Stopwatch.Frequency);
            var to = phaseStart + (long)((sequence + 1) * 5d * Stopwatch.Frequency);
            var bucket = captures.Where(value =>
                value.StopwatchTimestamp >= from && value.StopwatchTimestamp < to).ToArray();
            if (bucket.Length == 0)
                throw new InvalidDataException("A 5-second telemetry trend bucket is empty.");
            result.Add(AggregateTrendPoint(
                phase,
                sequence,
                (sequence + 1) * 5,
                bucket));
        }
        return result;
    }

    private static TuningCheckupTrendPoint AggregateTrendPoint(
        string phase,
        int sequence,
        int elapsedSeconds,
        IReadOnlyList<CapturedTelemetry> captures)
    {
        if (captures.Count is < 1 or > 11)
            throw new InvalidDataException("A 5-second telemetry bucket has too many samples.");
        return new TuningCheckupTrendPoint(
            phase,
            sequence,
            elapsedSeconds,
            captures.Count,
            Round(captures.Average(value => value.Observation.TemperatureMilliCelsius)),
            Round(captures.Average(value => value.Observation.VcoreMicrovolts)),
            Round(captures.Average(value => value.Observation.PackagePowerMilliwatts)),
            Round(captures.Average(value => value.Observation.AverageEffectiveFrequencyMhz)));
    }

    private static TuningCheckupStageSummary Summarize(
        string phase,
        int duration,
        IReadOnlyList<CapturedTelemetry> raw,
        IReadOnlyList<TuningCheckupTrendPoint> trend) =>
        new(
            phase,
            duration,
            trend.Sum(value => value.SampleCount),
            Round(trend.Where(value => value.SampleCount > 0)
                .Average(value => value.TemperatureMilliCelsius)),
            raw.Max(value => value.Observation.TemperatureMilliCelsius),
            Round(trend.Where(value => value.SampleCount > 0)
                .Average(value => value.VcoreMicrovolts)),
            Round(trend.Where(value => value.SampleCount > 0)
                .Average(value => value.PackagePowerMilliwatts)),
            raw.Max(value => value.Observation.PackagePowerMilliwatts),
            Round(trend.Where(value => value.SampleCount > 0)
                .Average(value => value.AverageEffectiveFrequencyMhz)),
            raw.Min(value => value.Observation.MinimumEffectiveFrequencyMhz),
            raw.Max(value => value.Observation.MaximumEffectiveFrequencyMhz));

    private bool EvaluateTrendStability(
        List<TuningCheckupTrendPoint> trends,
        IReadOnlyList<CapturedTelemetry> raw,
        long phaseStart,
        int durationSeconds,
        int workerCount)
    {
        if (trends.Count < 24)
            return false;
        var tail = trends.TakeLast(24).ToArray();
        if (tail.Sum(value => value.SampleCount) < 228)
            return false;
        var trendWindow = tail.Select(value => new TuningCheckupObservation(
            TuningCheckupPhase.SteadyLoad,
            DateTimeOffset.UnixEpoch.AddSeconds(value.ElapsedSeconds),
            value.ElapsedSeconds * 1_000,
            value.TemperatureMilliCelsius,
            value.VcoreMicrovolts,
            value.PackagePowerMilliwatts,
            value.AverageEffectiveFrequencyMhz,
            value.AverageEffectiveFrequencyMhz,
            value.AverageEffectiveFrequencyMhz,
            true)).ToArray();
        var trendThresholds = TuningCheckupAnalysis.EvaluateStability(
            trendWindow,
            DateTimeOffset.UtcNow,
            TimeSpan.FromSeconds(5));
        var evaluationEnd = PhaseDeadline(phaseStart, durationSeconds);
        var windowStart = PhaseDeadline(
            phaseStart,
            durationSeconds - TuningCheckupAnalysis.StabilityWindowSeconds);
        var rawWindow = raw
            .Where(value =>
                value.StopwatchTimestamp >= windowStart &&
                value.StopwatchTimestamp < evaluationEnd)
            .Select(value => value.Observation)
            .ToArray();
        var expectedRaw = TuningCheckupAnalysis.StabilityWindowSeconds *
                          1_000d / TelemetryIntervalMilliseconds;
        var rawCoverage = Math.Min(1d, rawWindow.Length / expectedRaw);
        var rawThresholds = TuningCheckupAnalysis.EvaluateStability(
            rawWindow,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMilliseconds(TelemetryIntervalMilliseconds));
        // Use the five-second trend calculation, while
        // the local decision also retains 500 ms evidence so short thermal,
        // power, or frequency excursions cannot disappear inside a bucket mean.
        return trendThresholds.Satisfied && rawThresholds.Satisfied &&
               rawCoverage >= 0.95 &&
               HasRequiredWorkloadEvidence(workerCount, durationSeconds);
    }

    private bool HasRequiredWorkloadEvidence(int workerCount, int steadyDurationSeconds)
    {
        var expectedHeartbeats = checked(
            (TuningCheckupAnalysis.HeavyWarmupSeconds + steadyDurationSeconds) *
            1_000 / TelemetryIntervalMilliseconds);
        var minimumHeartbeats = checked((expectedHeartbeats * 95 + 99) / 100);
        return Volatile.Read(ref _steadyWorkersHealthy) != 0 &&
               Volatile.Read(ref _minimumSteadyActiveWorkers) == workerCount &&
               Volatile.Read(ref _workloadHeartbeatCount) >= minimumHeartbeats;
    }

    private TuningCheckupEvidence CreateEvidence(
        TuningCheckupStageSummary steady,
        IReadOnlyList<TuningCheckupTrendPoint> steadyTrend,
        IReadOnlyList<TuningCheckupCoreBoost> boost,
        TuningCheckupHardwareState state,
        IReadOnlyDictionary<int, int>? aligned,
        IReadOnlyDictionary<int, int>? alignedMinus8)
    {
        var first = steadyTrend.Take(12).Average(value => value.AverageEffectiveFrequencyMhz);
        var last = steadyTrend.TakeLast(12).Average(value => value.AverageEffectiveFrequencyMhz);
        return TuningCheckupAnalysis.EvaluateEvidence(
            _profile?.MaximumOperatingTemperatureCelsius,
            steady,
            boost,
            state.FmaxMhz,
            first,
            last,
            state.Offsets,
            aligned,
            alignedMinus8);
    }

    private void ApplyEvidence(TuningCheckupEvidence evidence, bool boostUncertain)
    {
        ThermalEvidenceIcon = evidence.Thermal switch
        {
            TuningCheckupThermalEvidence.InsufficientReference => "?",
            TuningCheckupThermalEvidence.HeadroomAvailable => "✓",
            TuningCheckupThermalEvidence.LimitedHeadroom => "●",
            _ => "▲",
        };
        ThermalConclusion = evidence.Thermal switch
        {
            TuningCheckupThermalEvidence.InsufficientReference => Zh(
                "温度资料不足：本地没有该型号的温度上限，不能判断余量。",
                "Thermal reference insufficient: no local model limit is available."),
            TuningCheckupThermalEvidence.HeadroomAvailable => Zh(
                "稳定段平均温度余量大于 10°C，散热余量充足。",
                "Stable-segment average headroom is above 10°C; thermal headroom is available."),
            TuningCheckupThermalEvidence.LimitedHeadroom => Zh(
                "稳定段平均温度余量为 5–10°C，余量有限。",
                "Stable-segment average headroom is 5–10°C; headroom is limited."),
            _ => Zh(
                "稳定段平均温度余量低于 5°C，接近型号上限。",
                "Stable-segment average headroom is below 5°C; it is near the model limit."),
        };
        if (evidence.ThermalPeakWarning)
        {
            ThermalEvidenceIcon = "▲";
            ThermalConclusion += Zh(
                " 瞬时峰值距上限不超过 2°C。",
                " Instantaneous peak headroom is at most 2°C.");
        }
        FrequencyConclusion = evidence.Frequency switch
        {
            TuningCheckupFrequencyEvidence.Maintained => Zh(
                "重负载末段相对首段保持在 ±2% 内。",
                "The final heavy segment stayed within ±2% of the initial segment."),
            TuningCheckupFrequencyEvidence.Declined => Zh(
                "重负载末段相对首段下降超过 3%；这里只陈述变化，不宣称故障或热降频。",
                "The final heavy segment declined by more than 3%; this is evidence of change, not a fault or throttling diagnosis."),
            _ => Zh(
                "重负载首末段差异处于中间范围，表现有波动。",
                "The initial-to-final heavy-load difference is in the intermediate range and is variable."),
        };
        FrequencyEvidenceIcon = evidence.Frequency switch
        {
            TuningCheckupFrequencyEvidence.Maintained => "✓",
            TuningCheckupFrequencyEvidence.Declined => "▲",
            _ => "●",
        };
        FrequencyConclusion += Zh(
            $" 轻载最高 effective 与 FMax 上限的事实差为 {evidence.LightBoostVsFmaxMhz:+0;-0;0} MHz。",
            $" Highest light effective clock minus the FMax limit is {evidence.LightBoostVsFmaxMhz:+0;-0;0} MHz.");
        if (boostUncertain)
        {
            FrequencyConclusion += Zh(
                " 部分核心两次均检测到后台负载污染，轻载结论标记为不确定。",
                " Some cores remained background-load polluted after retry, so light-load evidence is uncertain.");
        }
        CoConclusion = evidence.CoAggressiveness switch
        {
            TuningCheckupCoAggressiveness.Default => Zh("当前 CO 为默认值。", "Current CO is default."),
            TuningCheckupCoAggressiveness.MoreConservative => Zh("当前 CO 较保守。", "Current CO is more conservative."),
            TuningCheckupCoAggressiveness.Aligned => Zh("当前 CO 与对齐布局一致。", "Current CO matches the aligned layout."),
            TuningCheckupCoAggressiveness.AlignedToMinus8 => Zh("当前 CO 位于对齐至 -8 区间。", "Current CO is in the aligned-to-minus-8 range."),
            TuningCheckupCoAggressiveness.MoreAggressive => Zh("当前 CO 较激进。", "Current CO is more aggressive."),
            TuningCheckupCoAggressiveness.CustomMixed => Zh("当前 CO 为自定义混合布局。", "Current CO is a custom mixed layout."),
            _ => Zh("没有可比较的本机调校曲线参考。", "No compatible local tuning-curve reference is available."),
        };
        CoEvidenceIcon = evidence.CoAggressiveness switch
        {
            TuningCheckupCoAggressiveness.Default or
                TuningCheckupCoAggressiveness.Aligned => "✓",
            TuningCheckupCoAggressiveness.MoreAggressive => "▲",
            TuningCheckupCoAggressiveness.NoReference => "?",
            _ => "●",
        };
        CoConclusion += Zh(
            " 此分类不代表稳定，也不表示还能继续降低。",
            " This classification does not claim stability or additional undervolting headroom.");
        if (evidence.CoolingSuggestionApplies)
        {
            ThermalConclusion += Zh(
                " 温度接近上限且频率同步下降：先检查安装接触、硅脂、风道与风扇曲线，再考虑升级散热可能有帮助。",
                " Temperature is near the limit while frequency declines: check mounting contact, paste, airflow, and fan curve first; a cooling upgrade may then help.");
        }
    }

    private void ApplyIncompleteSteadyEvidence(
        TuningCheckupEvidence evidence,
        TuningCheckupStageSummary heavy,
        IReadOnlyList<TuningCheckupCoreBoost> boost)
    {
        ThermalEvidenceIcon = "?";
        FrequencyEvidenceIcon = "?";
        var averageTemperature = heavy.AverageTemperatureMilliCelsius / 1_000d;
        var peakTemperature = heavy.PeakTemperatureMilliCelsius / 1_000d;
        ThermalConclusion = _profile?.MaximumOperatingTemperatureCelsius is { } limit
            ? Zh(
                $"600 秒内未达到稳态；仅记录事实：平均 {averageTemperature:F1}°C、峰值 {peakTemperature:F1}°C、平均余量 {limit - averageTemperature:F1}°C，不给出稳态散热分类。",
                $"Steady state was not reached within 600 seconds. Facts only: {averageTemperature:F1}°C average, {peakTemperature:F1}°C peak, {limit - averageTemperature:F1}°C average headroom; no steady thermal classification is made.")
            : Zh(
                $"600 秒内未达到稳态；仅记录平均 {averageTemperature:F1}°C、峰值 {peakTemperature:F1}°C，且没有可信型号上限，不给出稳态散热分类。",
                $"Steady state was not reached within 600 seconds. Only the {averageTemperature:F1}°C average and {peakTemperature:F1}°C peak are reported; no trusted model limit or steady thermal classification is available.");
        FrequencyConclusion = Zh(
            $"600 秒内未达到稳态；重负载首末差异 {evidence.HeavyFrequencyChangePercent:+0.0;-0.0;0.0}%，轻载最高 effective 与 FMax 上限差 {evidence.LightBoostVsFmaxMhz:+0;-0;0} MHz。仅陈述变化，不判断保持、故障或热降频。",
            $"Steady state was not reached within 600 seconds. Heavy first-to-last change was {evidence.HeavyFrequencyChangePercent:+0.0;-0.0;0.0}%, and highest light effective clock minus FMax was {evidence.LightBoostVsFmaxMhz:+0;-0;0} MHz. These are facts only, not a maintained-clock, fault, or throttling diagnosis.");
        if (boost.Any(value => value.BackgroundLoadUncertain))
        {
            FrequencyConclusion += Zh(
                " 部分轻载核心在重试后仍受后台负载污染，相关证据不确定。",
                " Some light-load cores remained background-load polluted after retry, so that evidence is uncertain.");
        }
    }

    internal async Task DeleteReportAsync(Guid id)
    {
        if (_disposed || IsTestRunning || IsInitializing)
            return;
        await _host.DeleteTuningCheckupReportAsync(id, _lifetime.Token);
        await LoadHistoryAsync(_lifetime.Token);
    }

    private async Task LoadHistoryAsync(CancellationToken cancellationToken)
    {
        var reports = await _host.LoadTuningCheckupReportsAsync(cancellationToken);
        RebuildHistory(reports, reports.Count == 0 ? null : reports[0].ReportId);
    }

    private async Task UpdateComparisonAsync(
        TuningCheckupLocalReport report,
        CancellationToken cancellationToken)
    {
        var reports = await _host.LoadTuningCheckupReportsAsync(cancellationToken);
        RebuildHistory(reports, report.ReportId);
    }

    private void RebuildHistory(
        IReadOnlyList<TuningCheckupLocalReport> reports,
        Guid? selectedReportId)
    {
        History.Clear();
        var anchor = reports.Count == 0 ? null : reports[0];
        foreach (var report in reports.Take(TuningCheckupReportStore.MaximumReportCount))
        {
            var compatibility = anchor is null || report.ReportId == anchor.ReportId
                ? Zh("当前报告", "Current report")
                : Compatible(anchor.Identity, report.Identity)
                    ? Zh("兼容，可比较", "Compatible; comparable")
                    : Zh(
                        $"不兼容：{CompatibilityDifference(anchor.Identity, report.Identity, true)}",
                        $"Incompatible: {CompatibilityDifference(anchor.Identity, report.Identity, false)}");
            var steady = report.Stages.First(value => value.Phase == "steady_load");
            History.Add(new TuningCheckupHistoryRow(
                report,
                report.CompletedAtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                compatibility,
                $"FMax {report.FmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz · " +
                FormatCoRange(report.Offsets),
                report.SteadyStateReached
                    ? Zh(
                        $"稳态 {steady.AverageTemperatureMilliCelsius / 1_000d:F1}°C · {steady.AverageEffectiveFrequencyMhz} MHz",
                        $"Steady {steady.AverageTemperatureMilliCelsius / 1_000d:F1}°C · {steady.AverageEffectiveFrequencyMhz} MHz")
                    : Zh("未通过稳态复核", "Steady state unverified")));
        }
        SelectedHistory = History.FirstOrDefault(value => value.ReportId == selectedReportId) ??
                          History.FirstOrDefault();
    }

    private void ApplyHistorySelection(TuningCheckupHistoryRow? selected)
    {
        SelectedHistoryFrequency.Clear();
        CompatibleHistoryFrequency.Clear();
        if (selected is null)
        {
            ComparisonText = Zh("尚无本机报告。", "No local report is available.");
            return;
        }
        foreach (var point in selected.Report.Trend5Seconds
                     .Where(value => value.Phase == "steady_load")
                     .OrderBy(value => value.Sequence))
        {
            SelectedHistoryFrequency.Add(point.AverageEffectiveFrequencyMhz);
        }
        var previous = History
            .Select(value => value.Report)
            .Where(value => value.ReportId != selected.Report.ReportId &&
                value.CompletedAtUtc < selected.Report.CompletedAtUtc &&
                Compatible(value.Identity, selected.Report.Identity))
            .OrderByDescending(value => value.BaselineEligible)
            .ThenByDescending(value => value.CompletedAtUtc)
            .FirstOrDefault();
        if (previous is null)
        {
            ComparisonText = Zh(
                "没有身份、环境、拓扑、配置与协议都相同的历史报告；不兼容报告仅在下表并排显示，不生成改善结论。",
                "No prior report has the same identity, environment, topology, configuration, and protocol. Incompatible reports are shown side by side below without an improvement claim.");
            return;
        }
        foreach (var point in previous.Trend5Seconds
                     .Where(value => value.Phase == "steady_load")
                     .OrderBy(value => value.Sequence))
        {
            CompatibleHistoryFrequency.Add(point.AverageEffectiveFrequencyMhz);
        }
        var selectedSteady = selected.Report.Stages.First(value => value.Phase == "steady_load");
        var previousSteady = previous.Stages.First(value => value.Phase == "steady_load");
        var bothSteady = selected.Report.SteadyStateReached && previous.SteadyStateReached;
        var segmentName = bothSteady
            ? Zh("稳态段", "steady-state segment")
            : Zh("重负载阶段（至少一份未达到稳态）", "heavy-load segment (at least one report did not reach steady state)");
        ComparisonText = Zh(
            $"仅与兼容报告作事实比较：{segmentName}平均温度变化 {(selectedSteady.AverageTemperatureMilliCelsius - previousSteady.AverageTemperatureMilliCelsius) / 1_000d:+0.0;-0.0;0.0}°C，平均有效频率变化 {selectedSteady.AverageEffectiveFrequencyMhz - previousSteady.AverageEffectiveFrequencyMhz:+0;-0;0} MHz；不据此宣称改善。蓝线为所选报告，灰线为兼容历史。",
            $"Compatible reports are compared as facts only: {segmentName} average-temperature change {(selectedSteady.AverageTemperatureMilliCelsius - previousSteady.AverageTemperatureMilliCelsius) / 1_000d:+0.0;-0.0;0.0}°C; average effective-frequency change {selectedSteady.AverageEffectiveFrequencyMhz - previousSteady.AverageEffectiveFrequencyMhz:+0;-0;0} MHz. This is not an improvement claim. Blue is the selected report and gray is compatible history.");
    }

    private static string FormatCoRange(IReadOnlyDictionary<int, int> offsets)
    {
        var minimum = offsets.Values.Min();
        var maximum = offsets.Values.Max();
        return minimum == maximum ? $"CO {minimum}" : $"CO {minimum}…{maximum}";
    }

    private static string CompatibilityDifference(
        TuningCheckupCompatibilityIdentity current,
        TuningCheckupCompatibilityIdentity other,
        bool chinese)
    {
        if (!string.Equals(current.CpuModel, other.CpuModel, StringComparison.Ordinal))
            return chinese ? "处理器" : "processor";
        if (!string.Equals(current.EnvironmentId, other.EnvironmentId, StringComparison.OrdinalIgnoreCase))
            return chinese ? "硬件环境" : "hardware environment";
        if (!string.Equals(current.TopologyHash, other.TopologyHash, StringComparison.OrdinalIgnoreCase))
            return chinese ? "拓扑" : "topology";
        if (!string.Equals(current.ConfigurationHash, other.ConfigurationHash, StringComparison.OrdinalIgnoreCase))
            return chinese ? "CO/FMax 配置" : "CO/FMax configuration";
        return chinese ? "Arca/遥测/负载协议" : "Arca/telemetry/workload protocol";
    }

    private async Task OpenTuningCurvesAsync()
    {
        await StopRuntimeCoreAsync();
        await ReleaseActivityAsync();
        OpenTuningCurvesRequested?.Invoke(this, EventArgs.Empty);
    }

    internal static bool AtTemperatureLimit(double celsius, int? modelLimit) =>
        modelLimit is > 0 && celsius >= modelLimit.Value;

    private void StopTest() => CancelActiveTest();

    private void CancelActiveTest()
    {
        lock (_testCancellationGate)
            _testCancellation?.Cancel();
    }

    private void PopulateOffsets(IReadOnlyDictionary<int, int> offsets)
    {
        Offsets.Clear();
        foreach (var pair in offsets.OrderBy(value => value.Key))
            Offsets.Add(new TuningCheckupOffsetRow(pair.Key, pair.Value));
        var minimum = offsets.Values.Min();
        var maximum = offsets.Values.Max();
        CoRangeText = minimum == maximum
            ? $"CO {minimum}"
            : $"CO {minimum} … {maximum}";
    }

    private string PhaseLabel(TuningCheckupPhase phase) => phase switch
    {
        TuningCheckupPhase.BaselineObservation => Zh("测试前观察", "Pre-test observation"),
        TuningCheckupPhase.BoostProbe => Zh("逐核心轻载 Boost", "Per-core light boost"),
        TuningCheckupPhase.HeavyWarmup => Zh("重负载四级预热", "Four-level heavy warmup"),
        TuningCheckupPhase.SteadyLoad => Zh("重负载稳态观察", "Heavy steady-state observation"),
        TuningCheckupPhase.Completed => Zh("已完成", "Completed"),
        TuningCheckupPhase.Canceled => Zh("已停止", "Stopped"),
        TuningCheckupPhase.Failed => Zh("需重新开始", "Restart required"),
        _ => Zh("实时概览", "Live overview"),
    };

    private string Zh(string chinese, string english) =>
        L.Language == UiLanguage.ZhCn ? chinese : english;

    private static bool SameOffsets(
        IReadOnlyDictionary<int, int> first,
        IReadOnlyDictionary<int, int> second) =>
        first.Count == second.Count && first.All(pair =>
            second.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private static bool Compatible(
        TuningCheckupCompatibilityIdentity first,
        TuningCheckupCompatibilityIdentity second) =>
        string.Equals(first.CpuModel, second.CpuModel, StringComparison.Ordinal) &&
        string.Equals(first.EnvironmentId, second.EnvironmentId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.TopologyHash, second.TopologyHash, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.ConfigurationHash, second.ConfigurationHash, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.ProtocolVersion, second.ProtocolVersion, StringComparison.Ordinal);

    private static string ComputeConfigurationHash(TuningCheckupHardwareState state)
    {
        var lines = new List<string>
        {
            "curvealign-tuning-checkup-configuration-v1",
            $"fmaxMhz={state.FmaxMhz.ToString(CultureInfo.InvariantCulture)}",
        };
        lines.AddRange(state.Offsets.OrderBy(value => value.Key).Select(value =>
            $"offset={value.Key.ToString(CultureInfo.InvariantCulture)}:" +
            value.Value.ToString(CultureInfo.InvariantCulture)));
        var canonical = string.Join('\n', lines);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private static int Round(double value) => checked((int)Math.Round(
        value,
        MidpointRounding.AwayFromZero));

    private static void AppendSparkline(ObservableCollection<double> points, double value)
    {
        points.Add(value);
        while (points.Count > 120)
            points.RemoveAt(0);
    }

    private void ClearSparklines()
    {
        TemperatureSparkline.Clear();
        FrequencySparkline.Clear();
        PowerSparkline.Clear();
        VcoreSparkline.Clear();
    }

    private void RaiseCommandStates()
    {
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        RestartTelemetryCommand.RaiseCanExecuteChanged();
        OpenTuningCurvesCommand.RaiseCanExecuteChanged();
    }

    private Task TrackControlOperation(Func<Task> operation)
    {
        Task task;
        lock (_controlTasksGate)
        {
            if (_disposed)
                return Task.CompletedTask;
            try
            {
                task = operation();
            }
            catch (Exception exception)
            {
                task = Task.FromException(exception);
            }
            _controlTasks.Add(task);
        }
        _ = task.ContinueWith(
            completed =>
            {
                lock (_controlTasksGate)
                    _controlTasks.Remove(completed);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeTaskGate)
        {
            _disposeTask ??= DisposeCoreAsync();
            GC.SuppressFinalize(this);
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        Task[] controlTasks;
        lock (_controlTasksGate)
        {
            _disposed = true;
            controlTasks = _controlTasks.ToArray();
        }
        RaiseCommandStates();
        _lifetime.Cancel();
        CancelActiveTest();
        Task activeRun;
        lock (_activeRunGate)
            // Completed command errors have their own handler. Closing should only
            // drain an in-flight run and report errors from the actual cleanup.
            activeRun = _activeRunTask.IsCompleted ? Task.CompletedTask : _activeRunTask;
        Exception? cleanupError = null;
        try
        {
            await StopRuntimeCoreAsync();
        }
        catch (Exception exception)
        {
            cleanupError = exception;
        }
        try
        {
            await activeRun;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Expected close cancellation. RunCheckupAsync still executes its
            // workload cleanup and protected local-save boundary before ending.
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        try
        {
            await Task.WhenAll(controlTasks);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Expected while close drains initialization/restart/resume work.
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        var failureCleanup = _failureCleanupTask;
        if (failureCleanup is not null)
        {
            try
            {
                await failureCleanup;
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        try
        {
            await ReleaseActivityAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        // Do not dispose the gate. Resume/owner callbacks can already be queued
        // while close is draining the runtime; disposing here would let a queued
        // waiter acquire and then throw when releasing the disposed semaphore.
        _lifetime.Dispose();
        if (cleanupError is not null)
            throw cleanupError;
    }
}

internal static class InterlockedExtensions
{
    internal static void Min(ref int location, int value)
    {
        var current = Volatile.Read(ref location);
        while (value < current)
        {
            var observed = Interlocked.CompareExchange(ref location, value, current);
            if (observed == current)
                return;
            current = observed;
        }
    }
}
