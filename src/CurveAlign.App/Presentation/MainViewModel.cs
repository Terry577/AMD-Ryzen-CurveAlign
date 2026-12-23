// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Calculation.Engine;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Intrinsics.X86;
using System.Windows;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.App.Startup;
using CurveAlign.Infrastructure.Logging;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Sensors;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.App.Presentation;

internal sealed record UiCalculationEvent(
    string Name,
    IReadOnlyDictionary<string, object?> Data);

public sealed partial class MainViewModel : ObservableObject, IAsyncDisposable
{
    private readonly IUserInteraction _interaction;
    private readonly SynchronizationContext _uiContext;
    private readonly string _applicationRoot;
    private readonly string _componentRoot;
    private readonly string? _dotnetRoot;
    private readonly SettingsStore _settingsStore;
    private readonly HardwareInfoCache _hardwareInfoCache;
    private readonly LastAppliedConfigurationStore _lastAppliedConfigurationStore;
    private readonly ApplicationAuditWriter _applicationAuditWriter;
    private ProductSettings _settings = new();
    // Windows topology is retained only for scheduler affinity/group/NUMA data.
    // CPU identity and the physical-core namespace come from Arca SMU CLI.
    private WindowsTopologySnapshot? _topology;
    private CoreTopology? _smuCoreTopology;
    private HardwareInfoSnapshot? _runtimeHardwareInfo;
    private CpuInfo? _hardwareCpu;
    private StandardFmaxResolution? _cpuProfile;
    private CoreCcdTopology? _hardwareCcdTopology;
    private string? _automaticCalculationTopologyError;
    private CoreCcdTopology? _ccdTopology;
    private SystemSnapshot? _system;
    private CancellationTokenSource? _sessionCancellation;
    private SessionLogger? _logger;
    private Stopwatch? _stopwatch;
    private System.Threading.Timer? _stopwatchTimer;
    private bool _initialized;
    private bool _isInitializing;
    private bool _isBusy;
    private bool _isSmokeTestRunning;
    private string _processorName = "—";
    private string _coreThreadText = "—";
    private string _administratorText = "—";
    private string _smuStatus = "—";
    private string _voltageSourceStatus = "—";
    private bool _voltageSourceReady;
    private string _currentSensorText = "—";
    private string _rankingText = "";
    private readonly Dictionary<int, string> _rankingByCcd = [];
    private int _selectedCcdId;
    private readonly Dictionary<int, List<string>> _profileHeadersByCcd = [];
    private SensorOption? _selectedSensor;
    private SamplingPreset _selectedSamplingPreset = SamplingPreset.Fast;
    private CoFloorPreset _selectedCoFloorPreset = CoFloorPreset.Medium;
    private bool _useInternalWorkload = true;
    private bool _useMeasuredRanking;
    private bool _enableVoltageLimitTest;
    private int _minimumCoOffset = -40;
    private int _selectedFmaxMhz = 5225;
    private int? _detectedFmaxMhz;
    private int _applicationDefaultFmaxMhz = 5225;
    private bool _applicationFmaxAvailable;
    private string? _detectedArcaBackendVersion;
    private string? _detectedLegacyBackendVersion;
    private bool _fmaxAvailable;
    private string _phaseText = "—";
    private string _currentCoreText = "—";
    private string _currentCoText = "—";
    private string _currentVoltageText = "—";
    private string _referenceVoltageText = "—";
    private string _voltageDeltaText = "—";
    private string _sampleProgressText = "—";
    private string _lightLoadText = "—";
    private string _testFmaxText = "—";
    private string _elapsedText = "00:00:00";
    private int _progress;
    private string? _lastReportDirectory;
    private string _resultOrder = "quality";
    private bool _awaitingMeasuredRanking;
    private int? _reverseSearchCoreId;
    private string? _rankingSummaryOverride;
    private bool _resultStatusVisible = true;
    private string? _hardwareInfoError;

    public MainViewModel(
        IUserInteraction interaction,
        string? componentRoot = null,
        string? dotnetRoot = null,
        HardwareInfoCache? hardwareInfoCache = null,
        bool isScreenshotMode = false,
        string? settingsPath = null)
    {
        _interaction = interaction;
        IsScreenshotMode = isScreenshotMode;
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();
        _applicationRoot = AppContext.BaseDirectory;
        _componentRoot = Path.GetFullPath(componentRoot ?? _applicationRoot);
        _dotnetRoot = string.IsNullOrWhiteSpace(dotnetRoot)
            ? null
            : Path.GetFullPath(dotnetRoot);
        _settingsStore = new SettingsStore(
            settingsPath ?? LocalPaths.Settings);
        _lastAppliedConfigurationStore = new LastAppliedConfigurationStore(
            LocalPaths.LastApplied);
        _applicationAuditWriter = new ApplicationAuditWriter(
            Path.Combine(LocalPaths.Root, "logs", "hardware-application.jsonl"));
        _tuningCheckupReportStore = new TuningCheckupReportStore(
            Path.Combine(LocalPaths.Root, "checkup.cache"));
        _hardwareInfoCache = hardwareInfoCache ?? new HardwareInfoCache(
            new HardwareInfoStore(Path.Combine(LocalPaths.Root, "hardware-info.json")),
            new ArcaHardwareInfoProvider(ArcaSmuPath, _dotnetRoot));
        L = new Localizer(UiLanguage.System);
        DetectCommand = new AsyncCommand(
            () => DetectEnvironmentAsync(showFailure: true),
            () => ProductionActionsAllowed && IsIdle,
            HandleCommandError);
        RefreshSensorsCommand = new AsyncCommand(
            RefreshSensorsAsync,
            () => ProductionActionsAllowed && IsIdle,
            HandleCommandError);
        ValidateRankingCommand = new RelayCommand(ValidateRanking, () => IsIdle);
        StartCommand = new AsyncCommand(
            StartAlignmentAsync,
            () => ProductionActionsAllowed && IsIdle &&
                  HardwareEnvironmentReady(requireComponents: true) &&
                  SelectedSensor is not null && _hardwareCcdTopology is not null &&
                  string.IsNullOrWhiteSpace(_automaticCalculationTopologyError),
            HandleCommandError);
        StopCommand = new RelayCommand(
            StopAlignment,
            () => IsBusy && !IsSmokeTestRunning);
        SmokeTestCommand = new AsyncCommand(
            RunSmokeTestAsync,
            () => ProductionActionsAllowed &&
                  IsIdle &&
                  HardwareEnvironmentReady(requireComponents: true),
            HandleCommandError);
        OpenResultsCommand = new RelayCommand(
            () => _interaction.OpenFolder(_lastReportDirectory ?? ReportsRoot),
            () => Directory.Exists(_lastReportDirectory ?? ReportsRoot));
        OpenLogsCommand = new RelayCommand(
            () => _interaction.OpenFolder(LogsRoot),
            () => Directory.Exists(LogsRoot));
        OpenResultApplicationCommand = new RelayCommand(
            () => ResultApplicationRequested?.Invoke(this, EventArgs.Empty),
            () => CanOpenResultApplication);
    }

    public Localizer L { get; private set; }
    public string ProductVersion
    {
        get
        {
            _ = L;
            return $"v{ProductInfo.Version}";
        }
    }
    public string ProductSubtitle => L["subtitle"];
    public string CompactStatusText =>
        IsBusy || IsInitializing ? PhaseText : SmuStatus;
    public bool IsScreenshotMode { get; }
    internal bool SettingsLoadFailed { get; private set; }
    internal bool ProductionActionsAllowed =>
        AllowsProductionActions(IsScreenshotMode);
    public ObservableCollection<SensorOption> Sensors { get; } = [];
    public ObservableCollection<CoreResultRow> CoreRows { get; } = [];
    public ObservableCollection<CoreResultRow> VisibleCoreRows { get; } = [];
    public ObservableCollection<ChoiceItem<SamplingPreset>> SamplingChoices { get; } = [];
    public ObservableCollection<ChoiceItem<CoFloorPreset>> CoFloorChoices { get; } = [];
    public ObservableCollection<ChoiceItem<string>> ResultOrderChoices { get; } = [];
    public ObservableCollection<string> ProfileHeaders { get; } = [];

    public AsyncCommand DetectCommand { get; }
    public AsyncCommand RefreshSensorsCommand { get; }
    public RelayCommand ValidateRankingCommand { get; }
    public AsyncCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public AsyncCommand SmokeTestCommand { get; }
    public RelayCommand OpenResultsCommand { get; }
    public RelayCommand OpenLogsCommand { get; }
    public RelayCommand OpenResultApplicationCommand { get; }

    public event EventHandler<string>? ProfileColumnAdded;
    public event EventHandler? ProfileColumnsReset;
    public event EventHandler? SoftwareSettingsRequested;
    public event EventHandler? ResultApplicationRequested;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
                return;
            RaisePropertyChanged(nameof(IsIdle));
            RaisePropertyChanged(nameof(CanSelectCcd1));
            RaisePropertyChanged(nameof(CanOpenResultApplication));
            RaisePropertyChanged(nameof(CompactStatusText));
            RaiseCommandStates();
        }
    }
    public bool IsInitializing
    {
        get => _isInitializing;
        private set
        {
            if (!SetProperty(ref _isInitializing, value))
                return;
            RaisePropertyChanged(nameof(IsIdle));
            RaisePropertyChanged(nameof(CanSelectCcd1));
            RaisePropertyChanged(nameof(CanOpenResultApplication));
            RaisePropertyChanged(nameof(CompactStatusText));
            RaiseCommandStates();
        }
    }
    public bool IsIdle => !IsBusy && !IsInitializing && !IsSmokeTestRunning;
    public bool IsSmokeTestRunning
    {
        get => _isSmokeTestRunning;
        private set
        {
            if (!SetProperty(ref _isSmokeTestRunning, value))
                return;
            RaisePropertyChanged(nameof(IsIdle));
            RaisePropertyChanged(nameof(CanSelectCcd1));
            RaisePropertyChanged(nameof(CanOpenResultApplication));
            RaiseCommandStates();
            StopCommand.RaiseCanExecuteChanged();
        }
    }
    public bool ResultStatusVisible
    {
        get => _resultStatusVisible;
        private set => SetProperty(ref _resultStatusVisible, value);
    }
    public bool CanOpenResultApplication =>
        ProductionActionsAllowed &&
        IsIdle &&
        HardwareApplicationEnvironmentReady();
    public string RankingSummary
    {
        get
        {
            if (_rankingSummaryOverride is not null)
                return _rankingSummaryOverride;
            if (_awaitingMeasuredRanking)
                return L["ranking_measuring"];
            if (string.IsNullOrWhiteSpace(RankingText))
                return L["ranking_empty"];
            var coreIds = CurrentCcdCoreIds;
            if (!TryParseRanking(coreIds, RankingText, out var ranking))
                return L["ranking_incomplete"];
            return L.Format(
                "ranking_summary",
                ranking.ElementAtOrDefault(0),
                ranking.Count > 1 ? ranking[1] : ranking[0]);
        }
    }
    public string ProcessorName { get => _processorName; private set => SetProperty(ref _processorName, value); }
    public string CoreThreadText { get => _coreThreadText; private set => SetProperty(ref _coreThreadText, value); }
    public string AdministratorText { get => _administratorText; private set => SetProperty(ref _administratorText, value); }
    public string SmuStatus
    {
        get => _smuStatus;
        private set
        {
            if (SetProperty(ref _smuStatus, value))
                RaisePropertyChanged(nameof(CompactStatusText));
        }
    }
    public string VoltageSourceStatus
    {
        get => _voltageSourceStatus;
        private set => SetProperty(ref _voltageSourceStatus, value);
    }
    public string CurrentSensorText { get => _currentSensorText; private set => SetProperty(ref _currentSensorText, value); }
    public string RankingText
    {
        get => _rankingText;
        set
        {
            if (SetProperty(ref _rankingText, value))
            {
                _rankingByCcd[SelectedCcdId] = value;
                _awaitingMeasuredRanking = false;
                _rankingSummaryOverride = null;
                RaisePropertyChanged(nameof(RankingSummary));
            }
        }
    }
    public int SelectedCcdId => _selectedCcdId;
    public bool IsCcd0Selected => SelectedCcdId == 0;
    public bool IsCcd1Selected => SelectedCcdId == 1;
    public bool Ccd1Available => _ccdTopology?.CcdCount == 2;
    public bool CanSelectCcd1 => Ccd1Available && IsIdle;
    public SensorOption? SelectedSensor
    {
        get => _selectedSensor;
        set
        {
            if (SetProperty(ref _selectedSensor, value))
            {
                CurrentSensorText = value?.SensorName ?? "—";
                CurrentVoltageText = value?.VoltageText ?? "—";
                StartCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public SamplingPreset SelectedSamplingPreset
    {
        get => _selectedSamplingPreset;
        set
        {
            if (!SetProperty(ref _selectedSamplingPreset, value) || value == SamplingPreset.Custom)
                return;
            var profile = SamplingProfiles.Get(value);
            _settings = _settings with
            {
                SamplingPreset = value,
                SampleIntervalMilliseconds = profile.IntervalMs,
                SettleTimeSeconds = profile.SettleSeconds,
                SampleWindowSeconds = profile.WindowSeconds,
                VoltageToleranceV = profile.ToleranceV,
            };
            RaisePropertyChanged(nameof(SamplingSummary));
        }
    }
    public CoFloorPreset SelectedCoFloorPreset
    {
        get => _selectedCoFloorPreset;
        set
        {
            if (!SetProperty(ref _selectedCoFloorPreset, value) || value == CoFloorPreset.Custom)
                return;
            MinimumCoOffset = SamplingProfiles.CoFloor(value);
        }
    }
    public bool UseInternalWorkload
    {
        get => _useInternalWorkload;
        set
        {
            if (SetProperty(ref _useInternalWorkload, value))
                RaiseCommandStates();
        }
    }
    public bool UseMeasuredRanking { get => _useMeasuredRanking; set => SetProperty(ref _useMeasuredRanking, value); }
    public bool EnableVoltageLimitTest { get => _enableVoltageLimitTest; set => SetProperty(ref _enableVoltageLimitTest, value); }
    public int MinimumCoOffset
    {
        get => _minimumCoOffset;
        set
        {
            if (SetProperty(ref _minimumCoOffset, value))
            {
                RaisePropertyChanged(nameof(CoFloorSummary));
                RaisePropertyChanged(nameof(SearchSummary));
            }
        }
    }
    public string SamplingSummary =>
        L.Language == UiLanguage.ZhCn
            ? $"间隔 {_settings.SampleIntervalMilliseconds} ms    等待 {_settings.SettleTimeSeconds:G} s    " +
              $"采样 {_settings.SampleWindowSeconds:G} s    容差 ±{_settings.VoltageToleranceV * 1000:G} mV"
            : $"Interval {_settings.SampleIntervalMilliseconds} ms   Settle {_settings.SettleTimeSeconds:G} s   " +
              $"Sample {_settings.SampleWindowSeconds:G} s   Tolerance ±{_settings.VoltageToleranceV * 1000:G} mV";
    public string CoFloorSummary => MinimumCoOffset.ToString(CultureInfo.InvariantCulture);
    public string SearchSummary =>
        L.Format("mode_search", MinimumCoOffset);
    public int SelectedFmaxMhz
    {
        get => _selectedFmaxMhz;
        private set
        {
            if (SetProperty(ref _selectedFmaxMhz, value))
                RaisePropertyChanged(nameof(MainFmaxText));
        }
    }
    public string MainFmaxText => FmaxAvailable
        ? $"{SelectedFmaxMhz.ToString(CultureInfo.CurrentCulture)} MHz"
        : "—";
    public string DetectedFmaxText => _detectedFmaxMhz is int mhz
        ? L.Format("fmax_at_detection", mhz)
        : "";
    private void SetDetectedFmax(int? mhz)
    {
        _detectedFmaxMhz = mhz;
        RaisePropertyChanged(nameof(DetectedFmaxText));
    }
    public bool FmaxAvailable
    {
        get => _fmaxAvailable;
        private set
        {
            if (SetProperty(ref _fmaxAvailable, value))
            {
                RaisePropertyChanged(nameof(MainFmaxText));
                RaiseCommandStates();
            }
        }
    }
    public string PhaseText
    {
        get => _phaseText;
        private set
        {
            if (SetProperty(ref _phaseText, value))
                RaisePropertyChanged(nameof(CompactStatusText));
        }
    }
    public string CurrentCoreText { get => _currentCoreText; private set => SetProperty(ref _currentCoreText, value); }
    public string CurrentCoText { get => _currentCoText; private set => SetProperty(ref _currentCoText, value); }
    public string CurrentVoltageText { get => _currentVoltageText; private set => SetProperty(ref _currentVoltageText, value); }
    public string ReferenceVoltageText { get => _referenceVoltageText; private set => SetProperty(ref _referenceVoltageText, value); }
    public string VoltageDeltaText { get => _voltageDeltaText; private set => SetProperty(ref _voltageDeltaText, value); }
    public string SampleProgressText { get => _sampleProgressText; private set => SetProperty(ref _sampleProgressText, value); }
    public string LightLoadText { get => _lightLoadText; private set => SetProperty(ref _lightLoadText, value); }
    public string TestFmaxText { get => _testFmaxText; private set => SetProperty(ref _testFmaxText, value); }
    public string ElapsedText { get => _elapsedText; private set => SetProperty(ref _elapsedText, value); }
    public int Progress { get => _progress; private set => SetProperty(ref _progress, value); }
    public string ResultOrder
    {
        get => _resultOrder;
        set
        {
            if (SetProperty(ref _resultOrder, value))
                SortRows();
        }
    }
    public ProductSettings Settings => _settings;
    public string? HardwareInfoError => _hardwareInfoError;

    private static string ReportsRoot => Path.Combine(LocalPaths.Root, "reports");
    private static string LogsRoot => Path.Combine(LocalPaths.Root, "logs");
    private string ArcaSmuPath => Path.Combine(
        _componentRoot,
        "third_party",
        "ryzen-smu-cli",
        "ryzen-smu-cli.exe");
    private string LegacySmuPath => LegacyBackendFiles.Verify(_applicationRoot);
    private string SensorHelperPath => Path.Combine(
        _componentRoot,
        "sensor-helper",
        "CurveAlign.SensorHelper.exe");
    private string WorkloadHelperPath => Path.Combine(
        _componentRoot,
        "workload-helper",
        "CurveAlign.WorkloadHelper.exe");

    private static bool UsesLegacyVoltageSource(ProductSettings settings)
    {
        return settings.VoltageSource == VoltageSourceKind.SensorHelper;
    }

    private bool VoltageSourceComponentExists(ProductSettings settings) =>
        File.Exists(
            UsesLegacyVoltageSource(settings)
                ? SensorHelperPath
                : ArcaSmuPath);

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification =
            "The configuration-specific voltage source shares one call site.")]
    private string VoltageSourceName(ProductSettings settings) =>
        UsesLegacyVoltageSource(settings)
            ? L.Language == UiLanguage.ZhCn
                ? "传感器助手"
                : "Sensor Helper"
            : "SMU Vcore";

    private static string VoltageSourceIdentifier(ProductSettings settings) =>
        UsesLegacyVoltageSource(settings) ? "sensor_helper" : "smu_vcore";

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification =
            "The configuration-specific diagnostic mapping shares one call site.")]
    private string VoltageDiagnosticComponent() =>
        UsesLegacyVoltageSource(_settings) ? "sensor_helper" : "smu_cli";

    private void SetVoltageSourceStatus(bool ready)
    {
        _voltageSourceReady = ready;
        VoltageSourceStatus =
            $"{VoltageSourceName(_settings)} · " +
            (ready ? L["ready"] : L["not_ready"]);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1859",
        Justification =
            "CurveAlign supports two voltage-provider implementations.")]
    private IVoltageProvider CreateVoltageProvider(
        ProductSettings settings,
        SamplingSettings sampling)
    {
        sampling.Validate();
        return
            UsesLegacyVoltageSource(settings)
                ? new SensorHelperVoltageProvider(
                SensorHelperPath,
                (int)sampling.TargetInterval.TotalMilliseconds,
                sampling.StaleAfter,
                sampling.MaximumConsecutiveStaleSamples,
                _dotnetRoot)
                : new SmuVcoreVoltageProvider(
                    ArcaSmuPath,
                    (int)sampling.TargetInterval.TotalMilliseconds,
                    sampling.StaleAfter,
                    sampling.MaximumConsecutiveStaleSamples,
                    _dotnetRoot);
    }

    private async Task<IReadOnlyList<VoltageSensor>>
        EnumerateVoltageSensorsAsync(
            ProductSettings settings,
            CancellationToken cancellationToken)
    {
        await using var provider = CreateVoltageProvider(
            settings,
            settings.ToSamplingSettings() with
            {
                StaleAfter = TimeSpan.FromSeconds(3),
            });
        await provider.InitializeAsync(cancellationToken);
        return await provider.EnumerateVoltageSensorsAsync(cancellationToken);
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;
        _initialized = true;
        IsInitializing = true;
        try
        {
            try
            {
                _settings = IsScreenshotMode
                    ? new ProductSettings()
                    : await _settingsStore.LoadAsync(CancellationToken.None);
            }
            catch (InvalidDataException)
            {
                SettingsLoadFailed = true;
                throw;
            }
            _settings = SamplingProfiles.NormalizePreset(_settings);
            L = new Localizer(_settings.UiLanguage);
            RaisePropertyChanged(nameof(L));
            RaisePropertyChanged(nameof(RankingSummary));
            PopulateChoices();
            ApplySettingsToView();
            if (IsScreenshotMode)
            {
                PrepareEnvironmentForScreenshot();
                return;
            }
            await DetectEnvironmentAsync();
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public void RequestSoftwareSettings() => SoftwareSettingsRequested?.Invoke(this, EventArgs.Empty);

    public void SelectCcd(int ccdId)
    {
        if (!IsIdle || ccdId < 0 || ccdId >= (_ccdTopology?.CcdCount ?? 1))
            return;
        SelectCcdCore(ccdId);
    }

    public Task<HardwareInfoSnapshot?> LoadHardwareInfoAsync(
        CancellationToken cancellationToken) =>
        _hardwareInfoCache.LoadAsync(cancellationToken);

    internal bool DeviceTuningCurveUsesArcaBackend =>
        _settings.SmuBackend == SmuBackendKind.Arca;
    internal bool DeviceTuningCurveApplicationAvailable =>
        DeviceTuningCurveUsesArcaBackend && ApplicationFmaxAvailable;

    internal async Task<DeviceTuningCurveResolution> LoadDeviceTuningCurvesAsync(
        CancellationToken cancellationToken)
    {
        if (IsScreenshotMode)
            return CreateDeviceTuningCurveScreenshotFixture();

        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsIdle)
            throw new InvalidOperationException(L["hardware_info_busy"]);
        await EnsureCpuProfileAvailableAsync(cancellationToken);
        if (_system is null ||
            _topology is null ||
            _smuCoreTopology is null ||
            _hardwareCcdTopology is null ||
            _hardwareCpu is null ||
            _runtimeHardwareInfo is null)
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        var profile = _cpuProfile;
        if (profile is not
            {
                Matched: true,
                FmaxMhz: { } standardFmaxMhz,
            })
        {
            throw new InvalidOperationException(
                L.Language == UiLanguage.ZhCn
                    ? "本地型号目录中没有当前 CPU 的有效 FMax 档案。"
                    : "The local catalog has no valid FMax profile for this CPU.");
        }

        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            _system,
            _hardwareCpu,
            _hardwareCcdTopology);
        var topologyHash = LocalHistory.TopologyKey(_smuCoreTopology, _hardwareCcdTopology);
        return LocalHistory.Tuning(_hardwareCpu.Model, environmentId, topologyHash,
            _hardwareCpu.PhysicalCoreCount, _hardwareCcdTopology.CcdCount, standardFmaxMhz);
    }

    private static DeviceTuningCurveResolution
        CreateDeviceTuningCurveScreenshotFixture()
    {
        const int physicalCoreCount = 8;
        const int standardFmaxMhz = 5225;
        static DeviceTuningCurveSeries Series(
            string phase,
            int delta,
            IReadOnlyList<int> offsets,
            int voltageOffset,
            int highFrequencyDrop) => new(
                phase,
                delta,
                offsets.Select((offset, coreIndex) =>
                        new DeviceTuningCurveCoreOffset(coreIndex, offset))
                    .ToArray(),
                Enumerable.Range(0, CurveGrid.CurvePointCount)
                    .Select(index => new DeviceTuningCurvePoint(
                        standardFmaxMhz - CurveGrid.CurveRadiusMhz +
                        index * CurveGrid.CurveStepMhz,
                        1_112_000 + voltageOffset + index * 10_200 -
                        Math.Max(0, index - 12) * highFrequencyDrop))
                    .ToArray());

        int[] aligned = [-13, -17, -11, -20, -15, -18, -9, -14];
        var alignedMinus8 = aligned
            .Select(offset => Math.Clamp(
                offset - 8,
                CurveGrid.AlignedMinus8Floor,
                0))
            .ToArray();
        var curves = new DeviceTuningCurveSet(
            Series(
                CurveGrid.ZeroOffsetPhase,
                0,
                Enumerable.Repeat(0, physicalCoreCount).ToArray(),
                67_000,
                16_750),
            Series(
                CurveGrid.AlignedPhase,
                0,
                aligned,
                25_000,
                6_250),
            Series(
                CurveGrid.AlignedMinus8Phase,
                -8,
                alignedMinus8,
                0,
                0));
        return new DeviceTuningCurveResolution(
            "AMD Ryzen 7 9800X3D 8-Core Processor",
            new string('b', 64),
            new string('c', 64),
            physicalCoreCount,
            1,
            standardFmaxMhz,
            standardFmaxMhz - CurveGrid.CurveRadiusMhz,
            standardFmaxMhz + CurveGrid.CurveRadiusMhz,
            CurveGrid.CurveStepMhz,
            CurveGrid.CurvePointCount,
            curves);
    }

    internal async Task<SiliconQualityCurveResolution> LoadSiliconQualityCurvesAsync(
        CancellationToken cancellationToken)
    {
        if (IsScreenshotMode)
            return CreateSiliconQualityCurveScreenshotFixture();

        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsIdle)
            throw new InvalidOperationException(L["hardware_info_busy"]);
        await EnsureCpuProfileAvailableAsync(cancellationToken);
        var cpuModel = _hardwareCpu?.Model ??
            throw new InvalidOperationException(L["hardware_requirements"]);
        var profile = _cpuProfile;
        if (profile is not
            {
                Matched: true,
                FmaxMhz: { } standardFmaxMhz,
            })
        {
            throw new InvalidOperationException(
                L.Language == UiLanguage.ZhCn
                    ? "本地型号目录中没有当前 CPU 的有效 FMax 档案。"
                    : "The local catalog has no valid FMax profile for this CPU.");
        }

        if (_smuCoreTopology is null || _hardwareCcdTopology is null || _system is null || _hardwareCpu is null)
            throw new InvalidOperationException(L["hardware_requirements"]);
        return LocalHistory.Quality(cpuModel, LocalEnvironment(),
            LocalHistory.TopologyKey(_smuCoreTopology, _hardwareCcdTopology),
            _hardwareCpu.PhysicalCoreCount, _hardwareCcdTopology.CcdCount, standardFmaxMhz) with
        {
            CcdLayout = _hardwareCcdTopology.PhysicalCoreToCcd.OrderBy(p => p.Key).Select(p => p.Value).ToArray(),
        };
    }

    private static SiliconQualityCurveResolution
        CreateSiliconQualityCurveScreenshotFixture()
    {
        const int standardFmaxMhz = 5225;
        static SiliconQualityCurveSeries Series(int offsetMicrovolts) => new(
            Enumerable.Range(0, CurveGrid.CurvePointCount)
                .Select(index =>
                {
                    var distanceFromPeak = Math.Abs(index - 12);
                    var microvolts = 1_170_000 +
                        index * 9_000 -
                        Math.Max(0, index - 11) * 8_000 +
                        distanceFromPeak * 700 +
                        offsetMicrovolts;
                    return new SiliconQualityCurvePoint(
                        standardFmaxMhz - 200 + index * 25,
                        microvolts);
                })
                .ToArray());
        return new SiliconQualityCurveResolution(
            "AMD Ryzen 7 9800X3D 8-Core Processor",
            standardFmaxMhz,
            standardFmaxMhz - 200,
            standardFmaxMhz + 200,
            CurveGrid.CurveStepMhz,
            CurveGrid.CurvePointCount,
            Best: Series(-42_000),
            Worst: Series(38_000),
            Current: Series(-4_000));
    }

    public async Task<HardwareInfoSnapshot> RefreshHardwareInfoAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        if (!IsIdle)
            throw new InvalidOperationException(L["hardware_info_busy"]);
        IsInitializing = true;
        try
        {
            var snapshot = await _hardwareInfoCache.RefreshAsync(
                cancellationToken);
            _hardwareInfoError = null;
            ApplyRuntimeHardwareInformation(snapshot);
            var probe = new RyzenSmuCliBackend(
                ArcaSmuPath,
                hardwareWritesEnabled: false,
                legacyOutput: false,
                dotnetRoot: _dotnetRoot);
            var offsets = await probe.GetOffsetsAsync(cancellationToken);
            ApplyOperationalCoreInformation(snapshot, offsets.Count);
            var backend = new RyzenSmuCliBackend(
                ArcaSmuPath,
                _smuCoreTopology ??
                throw new BackendException(
                    "Operational CO topology is unavailable."),
                hardwareWritesEnabled: false,
                legacyOutput: false,
                dotnetRoot: _dotnetRoot);
            await backend.ValidateTopologyAsync(cancellationToken);
            _cpuProfile = await ResolveStartupCpuProfileAsync(
                backend,
                cancellationToken);
            ConfigureHardwareCcdTopology(_cpuProfile);
            await EnsureSavedRankingCompatibilityAsync();
            return snapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _hardwareInfoError = exception.Message;
            throw;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    internal ProductSettings PreviewPreferences(string path)
    {
        EnsureProductionActionsAllowed();
        var environment = _hardwareCpu is not null && _hardwareCcdTopology is not null && _system is not null
            ? LocalEnvironment() : null;
        return SettingsStore.ImportPreferences(path, _settings, _smuCoreTopology?.PhysicalCoreIds, environment,
            Sensors.Select(sensor => (sensor.SensorId, sensor.HardwareId, sensor.SensorName)).ToArray());
    }

    public async Task<bool> ApplySoftwareSettingsAsync(ProductSettings settings, bool importing = false)
    {
        EnsureProductionActionsAllowed();
        var restartForLanguage = InteractiveRestart.IsLanguageRestartRequired(
            settings.UiLanguage,
            L.Language,
            IsScreenshotMode);
        if (restartForLanguage && !IsIdle)
            throw new InvalidOperationException(L["language_restart_busy"]);
        var backendChanged = settings.SmuBackend != _settings.SmuBackend;
        if ((backendChanged || importing) && settings.SmuBackend == SmuBackendKind.Legacy)
            _ = LegacySmuPath;
        var voltageSourceChanged =
            settings.VoltageSource != _settings.VoltageSource;
        if (backendChanged && _settings.ApplySavedConfigurationAtStartup)
            throw new InvalidOperationException(L.Language == UiLanguage.ZhCn
                ? "请先关闭开机应用，再切换 SMU 后端。"
                : "Disable startup application before changing the SMU backend.");
        var nextSettings = (importing ? settings : CollectSettings()) with
        {
            UiLanguage = settings.UiLanguage,
            SmuBackend = settings.SmuBackend,
            VoltageSource = settings.VoltageSource,
            AdvancedModeEnabled = settings.AdvancedModeEnabled,
            MeasureCurveSweep = settings.MeasureCurveSweep,
        };
        if (importing && File.Exists(LocalPaths.Settings))
            File.Copy(LocalPaths.Settings, LocalPaths.Settings + ".before-import", overwrite: true);
        await _settingsStore.SaveAsync(nextSettings, CancellationToken.None);
        _settings = nextSettings;
        if (importing)
        {
            ApplySettingsToView();
            if (_ccdTopology is not null)
                ApplyCcdTopology(_ccdTopology, useSavedRanking: true);
            if (!backendChanged && !voltageSourceChanged)
                SelectedSensor = Sensors.FirstOrDefault(sensor =>
                    sensor.SensorId == nextSettings.SelectedSensorId &&
                    sensor.HardwareId == nextSettings.SelectedHardwareId &&
                    sensor.SensorName == nextSettings.SelectedSensorName) ?? SelectedSensor;
        }
        if (!restartForLanguage && (backendChanged || voltageSourceChanged))
            await DetectEnvironmentAsync();
        if (restartForLanguage)
            return true;
        return false;
    }

    internal bool ApplicationFmaxAvailable =>
        _applicationFmaxAvailable && _settings.SmuBackend == SmuBackendKind.Arca;

    internal int ApplicationDefaultFmaxMhz => _applicationDefaultFmaxMhz;
    internal string ApplicationSelectedSensorId =>
        SelectedSensor?.SensorId ?? "";
    internal string ApplicationSelectedSensorName =>
        SelectedSensor?.SensorName ?? L["select_sensor"];

    internal int ApplicationCcdFor(int physicalCoreId) =>
        _hardwareCcdTopology?.CcdFor(physicalCoreId) ??
        throw new InvalidOperationException(L["ccd_topology_unavailable"]);

    internal void PrepareResultApplicationForScreenshot() =>
        PrepareResultApplicationForScreenshot(
            ResultApplicationScreenshotFixture.Default);

    internal void PrepareResultApplicationForScreenshot(
        ResultApplicationScreenshotFixture fixture)
    {
        EnsureScreenshotPreviewMode();
        var coreCount = fixture.Topology ==
            ResultApplicationScreenshotTopology.SingleCcd9800X3D
                ? 8
                : 16;
        SetStandardFmax(coreCount == 8 ? 5225 : 5250);
        var topology = CoreTopology.Create(
            Enumerable.Range(0, coreCount).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core, core + coreCount]));
        var ccdCount = coreCount == 8 ? 1 : 2;
        _hardwareCcdTopology = CoreCcdTopology.Create(
            topology,
            ccdCount,
            topology.PhysicalCoreIds.ToDictionary(
                core => core,
                core => core / 8));
        SelectedSensor = new SensorOption(
            "screenshot-vcore",
            "/lpc/nct6687d/0",
            "Nuvoton NCT6687D-R",
            "CPU Core Voltage (SVI3 TFN)",
            1.0960);
    }

    internal void HandleResultApplicationError(Exception exception)
    {
        if (exception is OperationCanceledException)
            return;
        _ = ReportCommandFailureAsync(
            "result_application",
            exception);
        _ = _interaction.ShowErrorAsync(exception.Message, L["error"]);
    }

    internal bool ApplySavedConfigurationAtStartup =>
        _settings.ApplySavedConfigurationAtStartup;

    internal bool ApplyFmaxAtStartup => _settings.ApplyFmaxAtStartup;

    internal Task<WindowsStartupTaskStatus> GetApplicationStartupTaskStatusAsync(
        CancellationToken cancellationToken) =>
        WindowsStartupTaskManager.GetStatusAsync(
            WindowsStartupTaskManager.ExecutablePath(_applicationRoot),
            cancellationToken);

    private string LocalEnvironment() =>
        _system is not null && _hardwareCpu is not null && _hardwareCcdTopology is not null
            ? WindowsSystemProbe.ComputeEnvironmentIdentity(_system, _hardwareCpu, _hardwareCcdTopology)
            : throw new InvalidOperationException(L["hardware_requirements"]);

    internal Task<IReadOnlyList<ResultApplicationCandidate>> LoadCompatibleResultCandidatesAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        var profiles = LocalHistory.Profiles(LocalEnvironment());
        foreach (var item in profiles)
            ValidateApplicationConfigurationCompatibility(item);
        return Task.FromResult<IReadOnlyList<ResultApplicationCandidate>>(
            profiles.Select(ToResultApplicationCandidate).ToArray());
    }

    internal Task<AppliedConfiguration?> LoadActiveApplicationConfigAsync(CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        var active = LocalHistory.Active(LocalEnvironment());
        if (active is not null)
            ValidateApplicationConfigurationCompatibility(active);
        return Task.FromResult(active);
    }

    internal Task RenameLocalApplicationConfigAsync(Guid configurationId, string name, CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        LocalHistory.Rename(LocalEnvironment(), configurationId, name);
        return Task.CompletedTask;
    }

    internal Task<bool> ConfirmLocalApplicationConfigDeletionAsync(
        string configurationName) =>
        _interaction.ConfirmAsync(
            L.Format(
                "application_delete_local_config_confirm",
                configurationName),
            L["application_delete_local_config_title"]);

    internal Task DeleteLocalApplicationConfigAsync(Guid configurationId, CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        LocalHistory.Delete(LocalEnvironment(), configurationId);
        return Task.CompletedTask;
    }

    private Task<AppliedConfiguration> ActivateAndCacheConfigurationAsync(
        AppliedConfiguration requestedConfiguration, CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        cancellationToken.ThrowIfCancellationRequested();
        ValidateApplicationConfigurationCompatibility(requestedConfiguration);
        return Task.FromResult(LocalHistory.Activate(requestedConfiguration));
    }

    private static ResultApplicationCandidate ToResultApplicationCandidate(
        AppliedConfiguration configuration) => new()
        {
            Id = $"local:{configuration.LocalConfigurationId:N}:{configuration.LocalRevision}",
            CompletedAtUtc = configuration.SavedAtUtc,
            SourceKind = "local_configuration",
            SourceReportPath = configuration.SourceReportPath,
            CpuManufacturer = configuration.CpuManufacturer,
            CpuModel = configuration.CpuModel,
            PhysicalCoreCount = configuration.PhysicalCoreCount,
            LogicalProcessorCount = configuration.LogicalProcessorCount,
            CcdCount = configuration.CcdCount,
            CoreToCcd = configuration.CoreToCcd,
            Offsets = configuration.Offsets,
            TargetVoltagesByCcd = configuration.TargetVoltagesByCcd,
            FmaxMhz = configuration.FmaxMhz,
            LocalConfigurationId = configuration.LocalConfigurationId,
            LocalRevision = configuration.LocalRevision,
            AlgorithmVersion = configuration.AlgorithmVersion,
            ApplyFmax = configuration.ApplyFmax,
            ConfigurationName = configuration.LocalConfigurationName,
        };
    private static bool SameApplicationValues(
        AppliedConfiguration requested,
        AppliedConfiguration official) =>
        string.Equals(
            requested.EnvironmentId,
            official.EnvironmentId,
            StringComparison.OrdinalIgnoreCase) &&
        requested.PhysicalCoreCount == official.PhysicalCoreCount &&
        requested.CcdCount == official.CcdCount &&
        requested.FmaxMhz == official.FmaxMhz &&
        requested.Offsets.Count == official.Offsets.Count &&
        requested.Offsets.All(pair =>
            official.Offsets.TryGetValue(pair.Key, out var value) &&
            value == pair.Value) &&
        requested.CoreToCcd.OrderBy(pair => pair.Key).SequenceEqual(
            official.CoreToCcd.OrderBy(pair => pair.Key));

    internal async Task<LightLoadMonitorSession?> StartApplicationLightLoadAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        EnsureHardwareApplicationReady();
        if (_topology is null ||
            SelectedSensor is null ||
            !_voltageSourceReady ||
            !VoltageSourceComponentExists(_settings) ||
            !File.Exists(WorkloadHelperPath) ||
            !Avx2.IsSupported)
            throw new InvalidOperationException(L["hardware_requirements"]);
        if (!await _interaction.ConfirmAsync(
                L["application_load_warning"],
                L["application_load_warning_title"], cancellationToken))
            return null;

        await ValidateCurrentHardwareEnvironmentAsync(requireSelectedSensor: true);
        var session = new LightLoadMonitorSession(
            new AllLogicalWorkloadController(
                WorkloadHelperPath,
                _topology.LogicalProcessors,
                dotnetRoot: _dotnetRoot),
            CreateVoltageProvider(
                _settings,
                _settings.ToSamplingSettings() with
                {
                    StaleAfter = TimeSpan.FromSeconds(3),
                }));
        await RegisterOwnedHardwareActivityAsync(
            session,
            session.DisposeAsync,
            cancellationToken);
        try
        {
            await session.StartAsync(
                SelectedSensor.SensorId,
                _topology.LogicalProcessors[0].GlobalId,
                cancellationToken);
            return session;
        }
        catch
        {
            await EndOwnedHardwareActivityAsync(session);
            throw;
        }
    }

    internal async Task<HeavyLoadMonitorSession?> StartApplicationHeavyLoadAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        EnsureHardwareApplicationReady();
        if (_topology is null ||
            _smuCoreTopology is null ||
            !File.Exists(ArcaSmuPath) ||
            !File.Exists(WorkloadHelperPath) ||
            !Avx2.IsSupported ||
            !Fma.IsSupported)
        {
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        if (!await _interaction.ConfirmAsync(
                L["application_heavy_load_warning"],
                L["application_heavy_load_warning_title"], cancellationToken))
        {
            return null;
        }

        // Heavy-load telemetry is deliberately pinned to the bundled Arca
        // backend. The user's legacy-backend preference continues to control
        // CO/FMax reads and writes, but never this trusted Vcore/temperature
        // stream.
        var arcaBackend = new RyzenSmuCliBackend(
            ArcaSmuPath,
            _smuCoreTopology,
            hardwareWritesEnabled: false,
            legacyOutput: false,
            dotnetRoot: _dotnetRoot);
        await arcaBackend.ValidateTopologyAsync(cancellationToken);

        var session = new HeavyLoadMonitorSession(
            new HeavyLoadController(
                WorkloadHelperPath,
                _topology.LogicalProcessors,
                dotnetRoot: _dotnetRoot),
            new ArcaHeavyWorkloadTelemetryProvider(
                ArcaSmuPath,
                _dotnetRoot));
        await RegisterOwnedHardwareActivityAsync(
            session,
            session.DisposeAsync,
            cancellationToken);
        try
        {
            await session.StartAsync(cancellationToken);
            return session;
        }
        catch
        {
            await EndOwnedHardwareActivityAsync(session);
            throw;
        }
    }

    internal async Task<AppliedConfiguration?> ImportResultAsync(string[] paths)
    {
        EnsureProductionActionsAllowed();
        if (_hardwareCpu is null || !IsIdle)
            throw new InvalidOperationException(L["hardware_requirements"]);
        var template = CreateApplicationConfiguration(
            Enumerable.Range(0, _hardwareCpu.PhysicalCoreCount).ToDictionary(i => i, _ => 0),
            null, null);
        var chinese = L.Language == UiLanguage.ZhCn;
        var known = LocalHistory.Profiles(template.EnvironmentId).Select(item => item.SourceReportPath)
            .ToHashSet(StringComparer.Ordinal);
        var pending = new List<AppliedConfiguration>();
        var summary = new System.Text.StringBuilder();
        var duplicateCount = 0;
        var rejected = 0;
        foreach (var path in paths)
        {
            try
            {
                var profiles = await Task.Run(() => LocalHistory.ReadReports(path, template));
                foreach (var profile in profiles)
                    ValidateApplicationConfigurationCompatibility(profile);
                foreach (var profile in profiles)
                {
                    if (!known.Add(profile.SourceReportPath))
                    {
                        duplicateCount++;
                        continue;
                    }
                    var offsets = string.Join(", ", profile.Offsets.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
                    summary.AppendLine(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)} · {profile.LocalConfigurationName} · {profile.FmaxMhz} MHz");
                    summary.AppendLine(CultureInfo.InvariantCulture, $"CO  {offsets}");
                    pending.Add(profile);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
                or ArgumentException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException
                or FormatException or OverflowException)
            {
                rejected++;
                summary.AppendLine(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)} — {error.Message}");
            }
        }
        var totals = chinese
            ? $"{template.CpuModel} · 新增 {pending.Count}，重复 {duplicateCount}，不兼容 {rejected}。只保存候选，不激活、不写硬件或开机设置。"
            : $"{template.CpuModel} · {pending.Count} new, {duplicateCount} duplicates, {rejected} rejected. Save for review only. No activation, hardware or startup changes.";
        var prompt = $"{totals}\n\n{summary}";
        if (pending.Count == 0)
        {
            await _interaction.ShowInformationAsync(prompt, ProductInfo.DisplayName);
            return null;
        }
        if (!await _interaction.ConfirmAsync(prompt, ProductInfo.DisplayName))
            return null;
        if (LocalEnvironment() != template.EnvironmentId || !IsIdle)
            throw new InvalidOperationException(L["hardware_requirements"]);
        return LocalHistory.ImportBatch(pending)[0];
    }

    internal AppliedConfiguration CreateApplicationConfiguration(
        IReadOnlyDictionary<int, int> offsets,
        int? fmaxMhz,
        ResultApplicationCandidate? source,
        bool includeFmax = true)
    {
        if (_system is null ||
            _hardwareCpu is null ||
            _smuCoreTopology is null ||
            _hardwareCcdTopology is null)
            throw new InvalidOperationException(L["hardware_requirements"]);
        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            _system,
            _hardwareCpu,
            _hardwareCcdTopology);
        if (string.IsNullOrWhiteSpace(environmentId))
            throw new InvalidOperationException(L["application_environment_unavailable"]);
        var configuration = new AppliedConfiguration
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            EnvironmentId = environmentId,
            CpuManufacturer = _hardwareCpu.Manufacturer,
            CpuModel = _hardwareCpu.Model,
            PhysicalCoreCount = _hardwareCpu.PhysicalCoreCount,
            LogicalProcessorCount = _hardwareCpu.LogicalProcessorCount,
            CcdCount = _hardwareCcdTopology.CcdCount,
            CoreToCcd = new Dictionary<int, int>(
                _hardwareCcdTopology.PhysicalCoreToCcd),
            Offsets = new Dictionary<int, int>(offsets),
            FmaxMhz = includeFmax ? fmaxMhz : null,
            SourceKind = source?.SourceKind ?? "manual",
            SourceReportPath = source?.SourceReportPath ?? "",
            SourceCompletedAtUtc = source?.CompletedAtUtc,
            TargetVoltagesByCcd = source is null
                ? new Dictionary<int, double>()
                : new Dictionary<int, double>(source.TargetVoltagesByCcd),
            ObservedVoltageV = source?.ObservedVoltageV,
            ObservedVoltageAtUtc = source?.ObservedVoltageAtUtc,
            ObservedVoltageSensorId = source?.ObservedVoltageSensorId ?? "",
            ObservedVoltageSensorName = source?.ObservedVoltageSensorName ?? "",
            ApplyFmax = includeFmax && source?.ApplyFmax == true,
            LocalConfigurationId = source?.LocalConfigurationId,
            LocalRevision = source?.LocalRevision,
            AlgorithmVersion = source?.AlgorithmVersion ?? "",
            LocalConfigurationName = source?.ConfigurationName ?? "",
        };
        ApplicationConfigStore.Validate(configuration);
        ValidateApplicationConfigurationCompatibility(configuration);
        return configuration;
    }

    internal Task<AppliedConfiguration> SaveActiveApplicationConfigAsync(
        AppliedConfiguration configuration, CancellationToken cancellationToken) =>
        ActivateAndCacheConfigurationAsync(configuration, cancellationToken);

    internal async Task<WindowsStartupTaskStatus> SetApplicationStartupEnabledAsync(
        bool enabled,
        bool applyFmaxAtStartup,
        AppliedConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        return await ConfigureApplicationStartupAsync(
            enabled,
            applyFmaxAtStartup,
            configuration,
            cancellationToken);
    }

    private async Task<WindowsStartupTaskStatus> ConfigureApplicationStartupAsync(
        bool enabled,
        bool applyFmaxAtStartup,
        AppliedConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        if (enabled && configuration is null)
            throw new InvalidOperationException(L["application_last_applied_missing"]);
        if (configuration is not null)
            ValidateApplicationConfigurationCompatibility(configuration);
        if (applyFmaxAtStartup &&
            (!enabled || configuration?.FmaxMhz is null))
            throw new InvalidOperationException(L["application_fmax_startup_requires_value"]);
        if (configuration?.FmaxMhz is int startupFmax)
            HardwareSafety.ValidateFmax(startupFmax);
        var executable = WindowsStartupTaskManager.ExecutablePath(_applicationRoot);
        var boot = new LastAppliedConfigurationStore(LocalPaths.Boot);
        var oldStatus = await GetApplicationStartupTaskStatusAsync(cancellationToken);
        // Fail before saving settings or snapshots for a different installation.
        if (oldStatus.Exists && !oldStatus.IsOperational)
            throw new InvalidOperationException(L["application_startup_task_mismatch"]);
        if (enabled)
        {
            LocalHistory.RequireClear();
            await WindowsStartupTaskManager.CheckLegacyTaskAsync(cancellationToken);
            var preview = string.Join(", ", configuration!.Offsets.OrderBy(p => p.Key).Select(p => $"{p.Key}={p.Value}"));
            var fmax = applyFmaxAtStartup ? $"{configuration.FmaxMhz} MHz" : "—";
            if ((RequiresPhraseConfirmation &&
                 !await _interaction.RequirePhraseAsync(L["application_startup_phrase"],
                     "I UNDERSTAND", L["application_startup_title"])) ||
                !await _interaction.ConfirmAsync(
                    $"{L["application_startup_warning"]}\n\nCO  {preview}\nFMax  {fmax}",
                    L["application_startup_title"], cancellationToken))
                throw new OperationCanceledException(cancellationToken);
        }
        var disabled = CollectSettings() with
        {
            ApplySavedConfigurationAtStartup = false,
            ApplyFmaxAtStartup = false,
        };
        await _settingsStore.SaveAsync(disabled, cancellationToken);
        _settings = disabled;
        if (enabled && File.Exists(LocalPaths.Boot))
            File.Copy(LocalPaths.Boot, LocalPaths.Boot + ".previous", overwrite: true);
        try
        {
            if (enabled)
            {
                var snapshot = configuration! with
                {
                    SavedAtUtc = DateTimeOffset.UtcNow,
                    FmaxMhz = applyFmaxAtStartup ? configuration.FmaxMhz : null,
                    ApplyFmax = applyFmaxAtStartup,
                    BootBackend = disabled.SmuBackend.ToString(),
                    BootExecutable = executable,
                };
                await boot.SaveAsync(snapshot, cancellationToken);
                var readback = await boot.LoadAsync(cancellationToken);
                if (readback is null || readback.BootExecutable != executable ||
                    readback.BootBackend != snapshot.BootBackend || readback.ApplyFmax != snapshot.ApplyFmax ||
                    readback.FmaxMhz != snapshot.FmaxMhz ||
                    !snapshot.Offsets.OrderBy(p => p.Key).SequenceEqual(readback.Offsets.OrderBy(p => p.Key)))
                    throw new InvalidDataException("Startup snapshot failed verification.");
                ValidateApplicationConfigurationCompatibility(readback);
            }
            await WindowsStartupTaskManager.SetEnabledAsync(enabled, executable, cancellationToken);
            var status = await GetApplicationStartupTaskStatusAsync(cancellationToken);
            if (enabled != status.IsOperational)
                throw new InvalidOperationException("Startup registration did not match the requested state.");
            if (enabled)
            {
                var next = disabled with { ApplySavedConfigurationAtStartup = true, ApplyFmaxAtStartup = applyFmaxAtStartup };
                await _settingsStore.SaveAsync(next, cancellationToken);
                _settings = next;
            }
            return status;
        }
        catch (Exception exception)
        {
            if (enabled && File.Exists(LocalPaths.Boot + ".previous"))
                File.Copy(LocalPaths.Boot + ".previous", LocalPaths.Boot, overwrite: true);
            if (enabled && !oldStatus.Exists &&
                (await GetApplicationStartupTaskStatusAsync(CancellationToken.None)).IsOperational)
                await WindowsStartupTaskManager.SetEnabledAsync(false, executable, CancellationToken.None);
            throw new InvalidOperationException(
                L.Format("application_startup_task_failed", exception.Message), exception);
        }
    }

    private string BootChangeNotice(bool co, bool fmax)
    {
        if (!_settings.ApplySavedConfigurationAtStartup || (!co && !_settings.ApplyFmaxAtStartup))
            return "";
        var fields = co ? (fmax && _settings.ApplyFmaxAtStartup ? "CO + FMax" : "CO") : "FMax";
        return L.Language == UiLanguage.ZhCn
            ? $"\n\n验证成功后会同步开机配置中的 {fields}。"
            : $"\n\nVerified {fields} will also update the boot snapshot.";
    }

    private async Task UpdateBootSnapshotAsync(IReadOnlyDictionary<int, int>? offsets, int? fmax, CancellationToken token)
    {
        if (!_settings.ApplySavedConfigurationAtStartup ||
            (offsets is null && !_settings.ApplyFmaxAtStartup))
            return;
        var store = new LastAppliedConfigurationStore(LocalPaths.Boot);
        var old = await store.LoadAsync(token) ?? throw new InvalidDataException("Missing boot snapshot.");
        ValidateApplicationConfigurationCompatibility(old);
        if (!WindowsStartupTaskManager.MatchesInstallation(old.BootExecutable, _applicationRoot))
            throw new InvalidDataException(L["application_startup_task_mismatch"]);
        if (old.ApplyFmax != _settings.ApplyFmaxAtStartup || old.BootBackend != _settings.SmuBackend.ToString())
            throw new InvalidDataException("The boot settings have changed.");
        await store.SaveAsync(old with
        {
            Offsets = offsets ?? old.Offsets,
            FmaxMhz = old.ApplyFmax ? fmax ?? old.FmaxMhz : null,
            SavedAtUtc = DateTimeOffset.UtcNow,
        }, token);
    }

    private async Task SaveLastAppliedOffsetsAsync(
        AppliedConfiguration requestedConfiguration,
        IReadOnlyDictionary<int, int> appliedOffsets,
        CancellationToken cancellationToken)
    {

        AppliedConfiguration? previous = null;
        try
        {
            previous = await _lastAppliedConfigurationStore.LoadAsync(
                cancellationToken);
            if (previous is not null)
                ValidateApplicationConfigurationCompatibility(previous);
        }
        catch (Exception exception) when (
            exception is InvalidDataException or
                InvalidOperationException or
                ArgumentException)
        {
            // A newly verified application is authoritative. A stale, corrupt,
            // or no-longer-compatible snapshot must not prevent replacing it.
            previous = null;
        }

        await UpdateBootSnapshotAsync(appliedOffsets, null, cancellationToken);
        var preserveAppliedFmax = previous?.ApplyFmax == true &&
                                  previous.FmaxMhz is not null;
        var snapshot = requestedConfiguration with
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Offsets = new Dictionary<int, int>(appliedOffsets),
            FmaxMhz = preserveAppliedFmax ? previous!.FmaxMhz : null,
            ApplyFmax = preserveAppliedFmax,
        };
        ValidateApplicationConfigurationCompatibility(snapshot);
        await _lastAppliedConfigurationStore.SaveAsync(
            snapshot,
            cancellationToken);
    }

    private async Task SaveLastAppliedFmaxAsync(
        int appliedFmaxMhz,
        CancellationToken cancellationToken)
    {

        var previous = await _lastAppliedConfigurationStore.LoadAsync(
            cancellationToken);
        await UpdateBootSnapshotAsync(null, appliedFmaxMhz, cancellationToken);
        if (previous is null)
            return;
        ValidateApplicationConfigurationCompatibility(previous);
        var snapshot = previous with
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            FmaxMhz = appliedFmaxMhz,
            ApplyFmax = true,
        };
        await _lastAppliedConfigurationStore.SaveAsync(
            snapshot,
            cancellationToken);
    }

    private async Task SaveLastAppliedCombinedAsync(
        AppliedConfiguration requestedConfiguration,
        HardwareConfigurationApplyResult result,
        CancellationToken cancellationToken)
    {
        if (result.AppliedFmaxMhz is not { } appliedFmaxMhz)
        {
            throw new InvalidDataException(
                "A combined hardware application did not return an applied FMax value.");
        }
        var snapshot = requestedConfiguration with
        {
            SavedAtUtc = DateTimeOffset.UtcNow,
            Offsets = new Dictionary<int, int>(result.AppliedOffsets),
            FmaxMhz = appliedFmaxMhz,
            ApplyFmax = true,
        };
        ValidateApplicationConfigurationCompatibility(snapshot);

        if (!_settings.ApplySavedConfigurationAtStartup)
        {
            await _lastAppliedConfigurationStore.SaveAsync(snapshot, cancellationToken);
            return;
        }
        await _lastAppliedConfigurationStore.SaveWithBootUpdateAsync(
            snapshot, token => UpdateBootSnapshotAsync(snapshot.Offsets, appliedFmaxMhz, token),
            cancellationToken);
    }

    internal async Task<HardwareConfigurationSnapshot> ReadHardwareConfigurationAsync(
        CancellationToken cancellationToken)
    {
        EnsureProductionActionsAllowed();
        EnsureHardwareApplicationReady();
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(cancellationToken);
        var backend = CreateApplicationBackend(hardwareWritesEnabled: false);
        await backend.ValidateTopologyAsync(cancellationToken);
        var offsets = await backend.GetOffsetsAsync(cancellationToken);
        int? fmax = ApplicationFmaxAvailable
            ? await backend.GetFmaxAsync(cancellationToken)
            : null;
        return new HardwareConfigurationSnapshot(offsets, fmax);
    }

    internal async Task<bool> ApplyHardwareOffsetsAsync(
        AppliedConfiguration configuration,
        CancellationToken cancellationToken,
        Action? onHardwareVerified = null)
    {
        EnsureProductionActionsAllowed();
        LocalHistory.RequireClear();
        ValidateApplicationConfigurationCompatibility(configuration);
        EnsureHardwareApplicationReady();
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(cancellationToken);
        IsInitializing = true;
        try
        {
            var previewBackend = CreateApplicationBackend(hardwareWritesEnabled: false);
            await previewBackend.ValidateTopologyAsync(cancellationToken);
            var current = await previewBackend.GetOffsetsAsync(cancellationToken);
            var differences = configuration.Offsets
                .Where(pair => current.GetValueOrDefault(pair.Key) != pair.Value)
                .OrderBy(pair => pair.Key)
                .Select(pair =>
                    $"{L["core"]} {pair.Key}: " +
                    $"{current.GetValueOrDefault(pair.Key)} → {pair.Value}")
                .ToArray();
            var preview = differences.Length == 0
                ? L["application_no_co_changes"]
                : string.Join(Environment.NewLine, differences);
            if ((RequiresPhraseConfirmation &&
                 !await _interaction.RequirePhraseAsync(
                     L["application_apply_phrase"],
                     "I UNDERSTAND",
                     L["application_apply_title"])) ||
                !await _interaction.ConfirmAsync(
                    L.Format("application_apply_warning", preview) + BootChangeNotice(true, false),
                    L["application_apply_title"]))
            {
                return false;
            }

            HardwareConfigurationApplyResult result;
            try
            {
                var backend = CreateApplicationBackend(hardwareWritesEnabled: true);
                await backend.ValidateTopologyAsync(cancellationToken);
                result = await HardwareConfigurationApplier.ApplyAsync(
                    backend,
                    configuration.Offsets,
                    frequencyBackend: null,
                    targetFmaxMhz: null,
                    cancellationToken,
                    beforeWrite: (co, mhz) => LocalHistory.BeginVerifiedChange("offsets", current, null, co, mhz));
                LocalHistory.FinishChange();
                onHardwareVerified?.Invoke();
                await WriteApplicationAuditAsync(
                    "apply_offsets",
                    true,
                    configuration,
                    result.PreviousOffsets,
                    result.AppliedOffsets,
                    null,
                    null,
                    null);
            }
            catch (Exception exception)
            {
                await WriteApplicationAuditAsync(
                    "apply_offsets",
                    false,
                    configuration,
                    null,
                    configuration.Offsets,
                    null,
                    null,
                    exception);
                throw;
            }

            try
            {
                await SaveLastAppliedOffsetsAsync(
                    configuration,
                    result.AppliedOffsets,
                    cancellationToken);
            }
            catch (Exception exception) when (
                exception is InvalidDataException or
                    InvalidOperationException or
                    ArgumentException or
                    IOException or
                    UnauthorizedAccessException or
                    System.Security.Cryptography.CryptographicException or
                    PlatformNotSupportedException)
            {
                throw new InvalidOperationException(
                    L.Format(
                        "application_last_applied_save_failed",
                        exception.Message),
                    exception);
            }

            await _interaction.ShowInformationAsync(
                L["application_apply_complete"],
                L["application_apply_title"]);
            return true;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    internal async Task<bool> ApplyHardwareFmaxAsync(
        int fmaxMhz,
        CancellationToken cancellationToken,
        Action? onHardwareVerified = null)
    {
        EnsureProductionActionsAllowed();
        LocalHistory.RequireClear();
        EnsureHardwareApplicationReady();
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(cancellationToken);
        IsInitializing = true;
        try
        {
            if (!ApplicationFmaxAvailable)
                throw new InvalidOperationException(L["application_fmax_unavailable"]);
            HardwareSafety.ValidateFmax(fmaxMhz);
            var previewBackend = CreateApplicationBackend(hardwareWritesEnabled: false);
            await previewBackend.ValidateTopologyAsync(cancellationToken);
            var current = await previewBackend.GetFmaxAsync(cancellationToken);
            if ((RequiresPhraseConfirmation &&
                 !await _interaction.RequirePhraseAsync(
                     L["application_apply_phrase"],
                     "I UNDERSTAND",
                     L["application_fmax_title"])) ||
                !await _interaction.ConfirmAsync(
                    L.Format("application_fmax_warning", current, fmaxMhz) + BootChangeNotice(false, true),
                    L["application_fmax_title"]))
            {
                return false;
            }

            (int PreviousFmaxMhz, int AppliedFmaxMhz) result;
            try
            {
                var backend = CreateApplicationBackend(hardwareWritesEnabled: true);
                await backend.ValidateTopologyAsync(cancellationToken);
                result = await HardwareConfigurationApplier.ApplyFmaxAsync(
                    backend,
                    fmaxMhz,
                    cancellationToken,
                    mhz => LocalHistory.BeginVerifiedChange("fmax", null, current, null, mhz));
                LocalHistory.FinishChange();
                onHardwareVerified?.Invoke();
                await WriteApplicationAuditAsync(
                    "apply_fmax",
                    true,
                    null,
                    null,
                    null,
                    result.PreviousFmaxMhz,
                    result.AppliedFmaxMhz,
                    null);
            }
            catch (Exception exception)
            {
                await WriteApplicationAuditAsync(
                    "apply_fmax",
                    false,
                    null,
                    null,
                    null,
                    current,
                    fmaxMhz,
                    exception);
                throw;
            }

            try
            {
                await SaveLastAppliedFmaxAsync(
                    result.AppliedFmaxMhz,
                    cancellationToken);
            }
            catch (Exception exception) when (
                exception is InvalidDataException or
                    InvalidOperationException or
                    ArgumentException or
                    IOException or
                    UnauthorizedAccessException or
                    System.Security.Cryptography.CryptographicException or
                    PlatformNotSupportedException)
            {
                throw new InvalidOperationException(
                    L.Format(
                        "application_last_applied_fmax_save_failed",
                        exception.Message),
                    exception);
            }

            UpdateApplicationDefaultFmax(result.AppliedFmaxMhz);
            await _interaction.ShowInformationAsync(
                L["application_fmax_complete"],
                L["application_fmax_title"]);
            return true;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    internal async Task<bool> ApplyDeviceTuningConfigurationAsync(
        IReadOnlyDictionary<int, int> offsets,
        int fmaxMhz,
        string phase,
        CancellationToken cancellationToken,
        Action? onHardwareVerified = null)
    {
        EnsureProductionActionsAllowed();
        LocalHistory.RequireClear();
        EnsureHardwareApplicationReady();
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(cancellationToken);
        if (!DeviceTuningCurveApplicationAvailable)
            throw new InvalidOperationException(L["tuning_curve_legacy_disabled"]);
        if (phase is not CurveGrid.ZeroOffsetPhase and
            not CurveGrid.AlignedPhase and
            not CurveGrid.AlignedMinus8Phase)
        {
            throw new InvalidDataException(
                "The selected tuning-curve phase is invalid.");
        }
        await ValidateCurrentHardwareEnvironmentAsync(requireSelectedSensor: false);
        var curves = (await LoadDeviceTuningCurvesAsync(cancellationToken)).CurveSet;
        var verified = phase switch
        {
            CurveGrid.ZeroOffsetPhase => curves?.ZeroOffset,
            CurveGrid.AlignedPhase => curves?.Aligned,
            CurveGrid.AlignedMinus8Phase => curves?.AlignedMinus8,
            _ => null,
        };
        if (verified is null || !verified.Points.Any(p => p.FmaxMhz == fmaxMhz) ||
            offsets.Count != verified.Offsets.Count ||
            verified.Offsets.Any(p => !offsets.TryGetValue(p.CoreIndex, out var co) || co != p.Offset))
            throw new InvalidDataException("Preset no longer matches the latest complete local run. Refresh curves.");
        HardwareSafety.ValidateAppliedOffsets(offsets);
        HardwareSafety.ValidateFmax(fmaxMhz);
        var configuration = CreateApplicationConfiguration(
            offsets,
            fmaxMhz,
            source: null) with
        {
            SourceKind = "device_tuning_curve",
            SourceReportPath = phase,
            AlgorithmVersion = CalculationAlgorithm.Version,
            ApplyFmax = true,
        };
        ValidateApplicationConfigurationCompatibility(configuration);

        IsInitializing = true;
        try
        {
            var previewBackend = CreateApplicationBackend(hardwareWritesEnabled: false);
            await previewBackend.ValidateTopologyAsync(cancellationToken);
            var currentOffsets = await previewBackend.GetOffsetsAsync(cancellationToken);
            var currentFmax = await previewBackend.GetFmaxAsync(cancellationToken);
            var differences = offsets
                .Where(pair => currentOffsets.GetValueOrDefault(pair.Key) != pair.Value)
                .OrderBy(pair => pair.Key)
                .Select(pair =>
                    $"{L["core"]} {pair.Key}: " +
                    $"{currentOffsets.GetValueOrDefault(pair.Key)} → {pair.Value}")
                .ToArray();
            var coPreview = differences.Length == 0
                ? L["application_no_co_changes"]
                : string.Join(Environment.NewLine, differences);
            var phaseLabel = L[
                phase switch
                {
                    CurveGrid.ZeroOffsetPhase => "tuning_curve_phase_zero",
                    CurveGrid.AlignedPhase => "tuning_curve_phase_aligned",
                    CurveGrid.AlignedMinus8Phase =>
                        "tuning_curve_phase_aligned_minus8",
                    _ => "tuning_curve_phase_unknown",
                }];
            var preview = L.Format(
                "tuning_curve_apply_warning",
                phaseLabel,
                coPreview,
                currentFmax,
                fmaxMhz);
            if ((RequiresPhraseConfirmation &&
                 !await _interaction.RequirePhraseAsync(
                     L["application_apply_phrase"],
                     "I UNDERSTAND",
                     L["tuning_curve_apply_title"])) ||
                !await _interaction.ConfirmAsync(
                    preview + BootChangeNotice(true, true),
                    L["tuning_curve_apply_title"]))
            {
                return false;
            }

            HardwareConfigurationApplyResult? result = null;
            try
            {
                var backend = CreateApplicationBackend(hardwareWritesEnabled: true);
                await backend.ValidateTopologyAsync(cancellationToken);
                result = await HardwareConfigurationApplier.ApplyAsync(
                    backend,
                    configuration.Offsets,
                    backend,
                    fmaxMhz,
                    cancellationToken,
                    (verified, token) => SaveLastAppliedCombinedAsync(configuration, verified, token),
                    (co, mhz) => LocalHistory.BeginVerifiedChange("preset", currentOffsets, currentFmax, co, mhz));
                LocalHistory.FinishChange();
                onHardwareVerified?.Invoke();
            }
            catch (Exception exception)
            {
                await WriteApplicationAuditAsync(
                    "apply_tuning_curve",
                    false,
                    configuration,
                    currentOffsets,
                    configuration.Offsets,
                    currentFmax,
                    fmaxMhz,
                    exception);
                throw;
            }

            await WriteApplicationAuditAsync(
                "apply_tuning_curve",
                true,
                configuration,
                result.PreviousOffsets,
                result.AppliedOffsets,
                result.PreviousFmaxMhz,
                result.AppliedFmaxMhz,
                null);

            UpdateApplicationDefaultFmax(fmaxMhz);
            await _interaction.ShowInformationAsync(
                L["tuning_curve_apply_complete"],
                L["tuning_curve_apply_title"]);
            return true;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public void SetCustomSampling(
        int intervalMilliseconds,
        double settleSeconds,
        double windowSeconds,
        double toleranceMillivolts)
    {
        _settings = _settings with
        {
            SamplingPreset = SamplingPreset.Custom,
            SampleIntervalMilliseconds = intervalMilliseconds,
            SettleTimeSeconds = settleSeconds,
            SampleWindowSeconds = windowSeconds,
            VoltageToleranceV = toleranceMillivolts / 1000,
        };
        _selectedSamplingPreset = SamplingPreset.Custom;
        RaisePropertyChanged(nameof(SelectedSamplingPreset));
        RaisePropertyChanged(nameof(SamplingSummary));
    }

    public void SetCustomCoFloor(int value)
    {
        _selectedCoFloorPreset = CoFloorPreset.Custom;
        RaisePropertyChanged(nameof(SelectedCoFloorPreset));
        MinimumCoOffset = value;
    }

    private async Task DetectEnvironmentAsync(bool showFailure = false)
    {
        EnsureProductionActionsAllowed();
        if (IsBusy)
            return;
        var ownsOperationState = !IsInitializing;
        if (ownsOperationState)
            IsInitializing = true;
        try
        {
            SmuStatus = L["detecting"];
            await Task.Yield();
            await DetectEnvironmentCoreAsync();
            if (showFailure &&
                !HardwareEnvironmentReady(requireComponents: true))
            {
                await _interaction.ShowErrorAsync(
                    string.IsNullOrWhiteSpace(_hardwareInfoError)
                        ? L["hardware_requirements"]
                        : _hardwareInfoError,
                    L["error"]);
            }
        }
        finally
        {
            if (ownsOperationState)
                IsInitializing = false;
        }
    }

    private async Task<HardwareInfoSnapshot> CaptureRuntimeHardwareInfoAsync()
    {
        var snapshot = await _hardwareInfoCache.RefreshAsync(CancellationToken.None);
        ApplyRuntimeHardwareInformation(snapshot);
        _hardwareInfoError = null;
        return snapshot;
    }

    private bool HardwareInformationMatchesCurrentSystem(
        HardwareInfoSnapshot snapshot) =>
        _runtimeHardwareInfo is not null &&
        string.Equals(
            snapshot.Hardware.Cpu.Trim(),
            _runtimeHardwareInfo.Hardware.Cpu.Trim(),
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(
            snapshot.Hardware.Cpuid.Trim(),
            _runtimeHardwareInfo.Hardware.Cpuid.Trim(),
            StringComparison.OrdinalIgnoreCase) &&
        snapshot.Topology == _runtimeHardwareInfo.Topology;

    private void ApplyRuntimeHardwareInformation(
        HardwareInfoSnapshot snapshot)
    {
        snapshot.Validate();
        _runtimeHardwareInfo = snapshot;
        _hardwareCpu = null;
        _smuCoreTopology = null;
    }

    private void ApplyOperationalCoreInformation(
        HardwareInfoSnapshot snapshot,
        int operationalCoreCount)
    {
        if (_topology is null)
            throw new BackendException(
                "Windows scheduler affinities are unavailable.");
        _automaticCalculationTopologyError = null;
        try
        {
            _smuCoreTopology = SmuSchedulerTopologyBuilder.Create(
                operationalCoreCount,
                _topology);
        }
        catch (BackendException exception)
        {
            // Windows scheduler visibility is not a CO read/write authority.
            // Preserve compact manual access with a synthetic, never-scheduled
            // topology, while keeping automatic workload execution blocked.
            _smuCoreTopology = CoreTopology.Create(
                Enumerable.Range(0, operationalCoreCount).ToDictionary(
                    core => core,
                    core => (IEnumerable<int>)[core]));
            _automaticCalculationTopologyError =
                exception.Message +
                " Compact CO values can still be read and applied manually, but " +
                "automatic calculation is unavailable.";
        }
        var logicalProcessorCount = Math.Max(
            operationalCoreCount,
            _topology.LogicalProcessorCount);
        _hardwareCpu = new CpuInfo(
            "AuthenticAMD",
            snapshot.Hardware.Cpu,
            operationalCoreCount,
            logicalProcessorCount,
            logicalProcessorCount > operationalCoreCount);
        if (_system is not null)
        {
            _system = _system with
            {
                CpuVendor = _hardwareCpu.Manufacturer,
                CpuModel = _hardwareCpu.Model,
                IsAmd = true,
                IsRyzen = _hardwareCpu.Model.Contains(
                    "Ryzen",
                    StringComparison.OrdinalIgnoreCase),
            };
        }
        ApplyHardwareProcessorSummary();
    }

    private async Task EnsureSavedRankingCompatibilityAsync()
    {
        if (_system is null ||
            _hardwareCpu is null ||
            _smuCoreTopology is null ||
            _hardwareCcdTopology is null)
        {
            return;
        }

        var environmentId = WindowsSystemProbe.ComputeEnvironmentIdentity(
            _system,
            _hardwareCpu,
            _hardwareCcdTopology);
        if (CoreRankingCompatibility.IsCompatible(
                _settings.CoreRanking,
                _smuCoreTopology.PhysicalCoreIds,
                _settings.RankingEnvironmentId,
                environmentId))
        {
            return;
        }

        _settings = _settings with
        {
            CoreRanking = [],
            RankingEnvironmentId = "",
        };
        RankingText = "";
        await _settingsStore.SaveAsync(_settings, CancellationToken.None);
    }

    private async Task DetectEnvironmentCoreAsync()
    {
        _topology = null;
        _smuCoreTopology = null;
        _runtimeHardwareInfo = null;
        _hardwareCpu = null;
        _hardwareInfoError = null;
        _cpuProfile = null;
        _hardwareCcdTopology = null;
        _automaticCalculationTopologyError = null;
        _detectedArcaBackendVersion = null;
        var primaryBlockingFailureReported = false;
        _detectedLegacyBackendVersion = null;
        _system = WindowsSystemProbe.CollectSystemSnapshot();
        // Windows inventory is display-only. SMU indices still require a successful probe.
        ProcessorName = string.IsNullOrWhiteSpace(_system.CpuModel) ? "—" : _system.CpuModel;
        CoreThreadText = "—";
        CoreRows.Clear();
        VisibleCoreRows.Clear();
        AdministratorText = _system.IsAdministrator ? L["yes"] : L["no"];
        SmuStatus = L["not_ready"];
        SetVoltageSourceStatus(ready: false);
        MarkFmaxCatalogUnavailable();
        if (_system.IsWindows)
        {
            try
            {
                _topology = WindowsSystemProbe.CollectTopology();
                CoreThreadText = $"{_topology.PhysicalCores.Count} / {_topology.LogicalProcessorCount}";
            }
            catch (Exception exception)
            {
                _hardwareInfoError = exception.Message;
                primaryBlockingFailureReported = true;
                await LogLocalFailureAsync(
                    "environment_detection",
                    "topology",
                    "windows_scheduler_topology_detection_failed",
                    blocking: true,
                    exception);
            }
        }
        if (_system.WindowsSupported &&
            _system.IsAdministrator &&
            _topology is not null)
        {
            if (File.Exists(ArcaSmuPath))
            {
                try
                {
                    var hardwareInfo = await CaptureRuntimeHardwareInfoAsync();
                    var arcaProbe = new RyzenSmuCliBackend(
                        ArcaSmuPath,
                        hardwareWritesEnabled: false,
                        legacyOutput: false,
                        dotnetRoot: _dotnetRoot);
                    _detectedArcaBackendVersion =
                        await arcaProbe.GetVersionAsync(CancellationToken.None);
                    var operationalOffsets = await arcaProbe.GetOffsetsAsync(
                        CancellationToken.None);
                    ApplyOperationalCoreInformation(
                        hardwareInfo,
                        operationalOffsets.Count);
                    var coreTopology = _smuCoreTopology ??
                        throw new BackendException(
                            "The compact operational CO indexes could not be assigned " +
                            "scheduler affinities.");
                    if (_hardwareCpu is null)
                    {
                        throw new BackendException(
                            "The SMU hardware information does not identify a supported AMD Ryzen processor.");
                    }
                    if (!WindowsSystemProbe.HasMinimumPhysicalCoreCount(
                            _hardwareCpu.PhysicalCoreCount))
                    {
                        throw new BackendException(
                            "The SMU hardware information does not contain a usable physical-core count.");
                    }
                    var arcaBackend = new RyzenSmuCliBackend(
                        ArcaSmuPath,
                        coreTopology,
                        false,
                        false,
                        dotnetRoot: _dotnetRoot);
                    await arcaBackend.ValidateTopologyAsync(CancellationToken.None);
                    await ReviewAfterInterruptionAsync(arcaBackend);
                    _cpuProfile = await ResolveStartupCpuProfileAsync(
                        arcaBackend,
                        CancellationToken.None);
                    ConfigureHardwareCcdTopology(_cpuProfile);
                    if (_hardwareCcdTopology is null)
                    {
                        throw new BackendException(
                            _hardwareInfoError ??
                            "The SMU CCD topology could not be determined.");
                    }
                    await EnsureSavedRankingCompatibilityAsync();
                    if (_settings.SmuBackend == SmuBackendKind.Legacy)
                    {
                        var legacyBackend = new RyzenSmuCliBackend(
                            LegacySmuPath,
                            coreTopology,
                            false,
                            true,
                            dotnetRoot: _dotnetRoot);
                        _detectedLegacyBackendVersion =
                            await legacyBackend.GetVersionAsync(CancellationToken.None);
                        await legacyBackend.ValidateTopologyAsync(CancellationToken.None);
                    }
                    SmuStatus = L["ready"];
                }
                catch (Exception exception)
                {
                    var pawnIoMissing = exception.ToString().Contains(
                        "PawnIO",
                        StringComparison.OrdinalIgnoreCase) &&
                        exception.ToString().Contains(
                            "not installed",
                            StringComparison.OrdinalIgnoreCase);
                    SmuStatus = L[pawnIoMissing ? "pawnio_missing" : "not_ready"];
                    _hardwareInfoError = pawnIoMissing
                        ? L.Language == UiLanguage.ZhCn
                            ? "未检测到 PawnIO。请另行获取官方安装程序，核对数字签名并完成安装。重新启动 CurveAlign 后再检测环境。"
                            : "PawnIO was not detected. Obtain the official installer separately, verify its digital signature, install it, restart CurveAlign and run detection again."
                        : exception.Message;
                    primaryBlockingFailureReported = true;
                    var ccdTopologyFailure =
                        _runtimeHardwareInfo is not null &&
                        _smuCoreTopology is not null &&
                        _hardwareCcdTopology is null;
                    var hardwareInformationFailure =
                        exception is InvalidDataException ||
                        _runtimeHardwareInfo is null ||
                        _smuCoreTopology is null;
                    await LogLocalFailureAsync(
                        "environment_detection",
                        pawnIoMissing
                            ? "pawnio"
                            : ccdTopologyFailure
                                ? "topology"
                                : hardwareInformationFailure
                                    ? "hardware_information"
                                    : "smu",
                        pawnIoMissing
                            ? "pawnio_not_installed"
                            : ccdTopologyFailure
                                ? "ccd_topology_mapping_failed"
                                : hardwareInformationFailure
                                    ? "hardware_information_probe_failed"
                                    : "smu_initialization_failed",
                        blocking: true,
                        exception);
                }
            }
            else
            {
                primaryBlockingFailureReported = true;
                _hardwareInfoError = L.Language == UiLanguage.ZhCn
                    ? $"未找到内嵌 Arca SMU 组件。请校验 {ProductInfo.ExecutableName} 的 SHA-256，并检查内嵌组件解压目录的权限。"
                    : $"The embedded Arca SMU component is missing. Verify the {ProductInfo.ExecutableName} SHA-256 digest and check permissions on the component extraction folder.";
                await LogLocalFailureAsync(
                    "environment_detection",
                    "components",
                    "arca_component_missing",
                    blocking: true,
                    detail: _hardwareInfoError);
            }
            if (!primaryBlockingFailureReported &&
                VoltageSourceComponentExists(_settings) &&
                (SmuStatus == L["ready"] || UsesLegacyVoltageSource(_settings)))
            {
                try
                {
                    var sensors = await EnumerateVoltageSensorsAsync(
                        _settings,
                        CancellationToken.None);
                    SetVoltageSourceStatus(sensors.Count > 0);
                    if (sensors.Count == 0)
                    {
                        primaryBlockingFailureReported = true;
                        _hardwareInfoError = L.Language == UiLanguage.ZhCn
                            ? "当前电压来源没有返回可用的核心电压。"
                            : "The selected voltage source did not return a usable core voltage.";
                        await LogLocalFailureAsync(
                            "environment_detection",
                            "voltage",
                            "voltage_source_not_ready",
                            blocking: true,
                            detail: _hardwareInfoError);
                    }
                }
                catch (Exception exception)
                {
                    SetVoltageSourceStatus(ready: false);
                    primaryBlockingFailureReported = true;
                    _hardwareInfoError ??= exception.Message;
                    await LogLocalFailureAsync(
                        "environment_detection",
                        "voltage",
                        "voltage_source_probe_failed",
                        blocking: true,
                        exception);
                }
            }
        }
        Sensors.Clear();
        SelectedSensor = null;
        if (!primaryBlockingFailureReported &&
            HardwareEnvironmentReady(requireComponents: true))
        {
            try
            {
                await RefreshSensorsCoreAsync();
            }
            catch (Exception exception)
            {
                SetVoltageSourceStatus(ready: false);
                await LogLocalFailureAsync(
                    "environment_detection",
                    "voltage",
                    "voltage_source_enumeration_failed",
                    blocking: true,
                    exception);
            }
        }

        if (!primaryBlockingFailureReported)
        {
            if (!_system.WindowsSupported)
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "platform",
                    "windows_version_or_architecture_unsupported",
                    blocking: true);
            }
            else if (!_system.IsAdministrator)
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "privilege",
                    "administrator_rights_missing",
                    blocking: true);
            }
            else if (_hardwareCpu is null)
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "platform",
                    "amd_ryzen_processor_required",
                    blocking: true);
            }
            else if (_topology is null ||
                     _smuCoreTopology is null ||
                     !WindowsSystemProbe.HasMinimumPhysicalCoreCount(
                         _hardwareCpu.PhysicalCoreCount))
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "topology",
                    "processor_topology_unusable",
                    blocking: true);
            }
            else if (!_voltageSourceReady ||
                     !VoltageSourceComponentExists(_settings))
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "voltage",
                    "voltage_source_not_ready",
                    blocking: true,
                    detail: _hardwareInfoError);
            }
            else if (UseInternalWorkload &&
                     (!File.Exists(WorkloadHelperPath) || !Avx2.IsSupported))
            {
                await LogLocalFailureAsync(
                    "environment_detection",
                    "workload",
                    "internal_workload_unavailable",
                    blocking: true,
                    additionalContext: new Dictionary<string, string>
                    {
                        ["helper_present"] =
                            File.Exists(WorkloadHelperPath) ? "true" : "false",
                        ["avx2_supported"] =
                            Avx2.IsSupported ? "true" : "false",
                    });
            }
        }
    }

    private async Task<StandardFmaxResolution?> ResolveStartupCpuProfileAsync(
        RyzenSmuCliBackend arcaBackend,
        CancellationToken cancellationToken = default)
    {
        if (!AllowsProductionActions(IsScreenshotMode))
        {
            SetStandardFmax(SelectedFmaxMhz);
            return null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        var profile = StandardFmaxLookup.Resolve(_hardwareCpu?.Model ?? ProcessorName);
        int? detected = null;
        try
        {
            detected = await arcaBackend.GetFmaxAsync(cancellationToken);
        }
        catch (BackendException exception)
        {
            await LogLocalFailureAsync(
                "environment_detection",
                "fmax",
                "fmax_probe_failed",
                blocking: false,
                exception);
        }
        // The detection snapshot must never replace the catalog or a pre-write readback.
        SetDetectedFmax(detected);
        if (profile.Matched && profile.FmaxMhz is int fmax)
        {
            SetStandardFmax(fmax);
            return new StandardFmaxResolution(true, fmax, profile.CcdCount, profile.NominalCoreCount);
        }
        if (detected is int fallback)
            SetApplicationDefaultFmax(fallback);
        else
            MarkFmaxCatalogUnavailable();
        return null;
    }

    private async Task EnsureCpuProfileAvailableAsync(
        CancellationToken cancellationToken)
    {
        if (_cpuProfile is not null)
            return;
        var topology = _smuCoreTopology;
        if (topology is null || _hardwareCpu is null || !File.Exists(ArcaSmuPath))
            return;
        var backend = new RyzenSmuCliBackend(
            ArcaSmuPath,
            topology,
            hardwareWritesEnabled: false,
            legacyOutput: false,
            dotnetRoot: _dotnetRoot);
        await backend.ValidateTopologyAsync(cancellationToken);
        _cpuProfile = await ResolveStartupCpuProfileAsync(backend, cancellationToken);
        ConfigureHardwareCcdTopology(_cpuProfile);
    }

    private void SetStandardFmax(int fmaxMhz)
    {
        HardwareSafety.ValidateFmax(fmaxMhz);
        SelectedFmaxMhz = fmaxMhz;
        UpdateApplicationDefaultFmax(fmaxMhz);
        FmaxAvailable = true;
    }

    internal void SetApplicationDefaultFmax(int fmaxMhz)
    {
        UpdateApplicationDefaultFmax(fmaxMhz);
        FmaxAvailable = false;
    }

    internal void UpdateApplicationDefaultFmax(int fmaxMhz)
    {
        HardwareSafety.ValidateFmax(fmaxMhz);
        _applicationDefaultFmaxMhz = fmaxMhz;
        _applicationFmaxAvailable = true;
    }

    internal void MarkFmaxCatalogUnavailable()
    {
        SetDetectedFmax(null);
        FmaxAvailable = false;
        _applicationFmaxAvailable = false;
    }

    private void ApplyHardwareProcessorSummary()
    {
        if (_hardwareCpu is null)
            throw new InvalidOperationException("SMU hardware information is unavailable.");
        ProcessorName = string.IsNullOrWhiteSpace(_hardwareCpu.Model)
            ? "AMD Ryzen"
            : _hardwareCpu.Model;
        CoreThreadText =
            $"{_hardwareCpu.PhysicalCoreCount} / {_hardwareCpu.LogicalProcessorCount}";
    }

    private async Task RefreshSensorsAsync()
    {
        EnsureProductionActionsAllowed();
        var ownsOperationState = !IsInitializing;
        if (ownsOperationState)
            IsInitializing = true;
        try
        {
            await RefreshSensorsCoreAsync();
        }
        finally
        {
            if (ownsOperationState)
                IsInitializing = false;
        }
    }

    private async Task RefreshSensorsCoreAsync()
    {
        var sensors = await EnumerateVoltageSensorsAsync(
            _settings,
            CancellationToken.None);
        var preferred = SensorSelection.SelectPreferred(
            sensors,
            _settings.SelectedSensorId,
            _settings.SelectedHardwareId,
            _settings.SelectedSensorName);
        Sensors.Clear();
        foreach (var sensor in sensors)
            Sensors.Add(new SensorOption(
                sensor.SensorId,
                sensor.HardwareId,
                sensor.HardwareName,
                sensor.SensorName,
                sensor.CurrentValueV));
        SelectedSensor = preferred is null
            ? null
            : Sensors.FirstOrDefault(sensor =>
                sensor.SensorId == preferred.SensorId &&
                sensor.HardwareId == preferred.HardwareId &&
                sensor.SensorName == preferred.SensorName);
        SetVoltageSourceStatus(SelectedSensor is not null);
    }

    private void ConfigureHardwareCcdTopology(
        StandardFmaxResolution? profile)
    {
        if (_smuCoreTopology is null)
        {
            _hardwareCcdTopology = null;
            return;
        }

        if (profile is not
            {
                Matched: true,
                CcdCount: { } nominalCcdCount,
                NominalCoreCount: { } nominalCoreCount,
            })
        {
            _hardwareCcdTopology = CoreCcdTopology.ForSingleCcd(
                _smuCoreTopology);
            _automaticCalculationTopologyError =
                L.Language == UiLanguage.ZhCn
                    ? "本地型号目录中没有当前 CPU 的有效档案。仍可读取并手动应用紧凑 CO，但自动计算不可用。"
                    : "The local catalog has no valid profile for this CPU. " +
                      "Compact CO values can still be read and applied manually, but " +
                      "automatic calculation is unavailable.";
            ApplyCcdTopology(_hardwareCcdTopology, useSavedRanking: true);
            return;
        }

        try
        {
            _hardwareCcdTopology = HardwareCcdTopologyBuilder.Create(
                _smuCoreTopology,
                nominalCcdCount,
                nominalCoreCount);
            ApplyCcdTopology(_hardwareCcdTopology, useSavedRanking: true);
        }
        catch (BackendException exception)
        {
            // Compact indexes are still safe for manual read/write. Only
            // automatic per-CCD calculation is unavailable for this rare
            // asymmetric layout.
            _hardwareCcdTopology = CoreCcdTopology.ForSingleCcd(
                _smuCoreTopology);
            _automaticCalculationTopologyError = exception.Message;
            ApplyCcdTopology(_hardwareCcdTopology, useSavedRanking: true);
        }
    }

    private void PrepareTopologyForScreenshot(int coreCount)
    {
        EnsureScreenshotPreviewMode();
        if (coreCount is not (8 or 16))
            throw new ArgumentOutOfRangeException(nameof(coreCount));
        var topology = CoreTopology.Create(
            Enumerable.Range(0, coreCount).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core, core + coreCount]));
        var ccdCount = coreCount is 12 or 16 ? 2 : 1;
        var coresPerCcd = coreCount / ccdCount;
        var ccdTopology = CoreCcdTopology.Create(
            topology,
            ccdCount,
            topology.PhysicalCoreIds.ToDictionary(
                core => core,
                core => core / coresPerCcd));
        ProcessorName = coreCount == 16
            ? "AMD Ryzen 9 9950X 16-Core Processor"
            : "AMD Ryzen 7 9800X3D 8-Core Processor";
        CoreThreadText = $"{coreCount} / {coreCount * 2}";
        ApplyCcdTopology(ccdTopology, useSavedRanking: false);
    }

    private void PrepareEnvironmentForScreenshot()
    {
        PrepareTopologyForScreenshot(8);
        AdministratorText = L["yes"];
        SmuStatus = L["ready"];
        SetVoltageSourceStatus(ready: true);
        var sensor = new SensorOption(
            "screenshot-vcore",
            "/lpc/nct6687d/0",
            "Nuvoton NCT6687D-R",
            "CPU Core Voltage (SVI3 TFN)",
            1.0960);
        Sensors.Clear();
        Sensors.Add(sensor);
        SelectedSensor = sensor;
        SetStandardFmax(5225);
        SetDetectedFmax(5250);
    }

    internal void PrepareDualCcdForScreenshot(int ccdId)
    {
        PrepareTopologyForScreenshot(16);
        foreach (var previewCcd in Enumerable.Range(0, _ccdTopology?.CcdCount ?? 1))
        {
            var ranking = _ccdTopology!.CoreIdsFor(previewCcd);
            _rankingByCcd[previewCcd] = string.Join(",", ranking);
            ApplyRanking(ranking, measured: false, previewCcd);
        }
        _rankingText = _rankingByCcd[0];
        SelectCcdCore(ccdId);
        RaisePropertyChanged(nameof(RankingText));
    }
    private void ApplyCcdTopology(
        CoreCcdTopology topology,
        bool useSavedRanking)
    {
        _ccdTopology = topology;
        _rankingByCcd.Clear();
        foreach (var ccdId in Enumerable.Range(0, topology.CcdCount))
        {
            var saved = useSavedRanking
                ? _settings.CoreRanking
                    .Where(core =>
                        topology.PhysicalCoreToCcd.TryGetValue(core, out var mapped) &&
                        mapped == ccdId)
                    .ToArray()
                : [];
            _rankingByCcd[ccdId] =
                saved.Length == topology.CoreIdsFor(ccdId).Count
                    ? string.Join(",", saved)
                    : "";
        }
        _selectedCcdId = 0;
        _rankingText = _rankingByCcd.GetValueOrDefault(0, "");
        RaisePropertyChanged(nameof(SelectedCcdId));
        RaisePropertyChanged(nameof(IsCcd0Selected));
        RaisePropertyChanged(nameof(IsCcd1Selected));
        RaisePropertyChanged(nameof(Ccd1Available));
        RaisePropertyChanged(nameof(CanSelectCcd1));
        RaisePropertyChanged(nameof(RankingText));
        RaisePropertyChanged(nameof(RankingSummary));
        ResetProfileState();
        ResetCoreRows();
    }

    private void SelectCcdCore(int ccdId)
    {
        if (ccdId == _selectedCcdId)
            return;
        _rankingByCcd[_selectedCcdId] = _rankingText;
        _selectedCcdId = ccdId;
        _rankingText = _rankingByCcd.GetValueOrDefault(ccdId, "");
        _rankingSummaryOverride = null;
        RaisePropertyChanged(nameof(SelectedCcdId));
        RaisePropertyChanged(nameof(IsCcd0Selected));
        RaisePropertyChanged(nameof(IsCcd1Selected));
        RaisePropertyChanged(nameof(RankingText));
        RaisePropertyChanged(nameof(RankingSummary));
        RefreshVisibleCoreRows();
        RefreshProfileColumnsForSelectedCcd();
        ReferenceVoltageText = VisibleCoreRows
            .Select(row => row.ReferenceVoltage)
            .FirstOrDefault(value => value is not null) is { } reference
            ? $"{reference:F4} V"
            : "—";
    }

    private IReadOnlyList<int> CurrentCcdCoreIds =>
        _ccdTopology?.CoreIdsFor(SelectedCcdId) ?? [];

    private void ValidateRanking()
    {
        if (string.IsNullOrWhiteSpace(RankingText))
        {
            ResetCoreRows();
            _ = _interaction.ShowInformationAsync(L["ranking_empty_help"], L["core_ranking"]);
            return;
        }
        if (!TryParseRanking(CurrentCcdCoreIds, RankingText, out var ranking))
        {
            _ = _interaction.ShowErrorAsync(L["ranking_invalid"], L["core_ranking"]);
            return;
        }
        ApplyRanking(ranking, measured: false, SelectedCcdId);
        _ = _interaction.ShowInformationAsync(L["ranking_valid"], L["core_ranking"]);
    }

    private async Task StartAlignmentAsync()
    {
        LocalHistory.RequireClear();
        EnsureProductionActionsAllowed();
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(CancellationToken.None);
        SensorOption selectedSensor;
        bool measureCurves;
        bool rankingWasEmpty;
        IReadOnlyList<int> ranking;
        IsInitializing = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(_automaticCalculationTopologyError))
            {
                throw new InvalidOperationException(
                    _automaticCalculationTopologyError);
            }
            selectedSensor = SelectedSensor ??
                             throw new InvalidOperationException(L["select_sensor"]);
            var ccdTopology = _ccdTopology ??
                              throw new InvalidOperationException(
                                  L["ccd_topology_unavailable"]);
            var combinedRanking = new List<int>();
            rankingWasEmpty = false;
            foreach (var ccdId in Enumerable.Range(0, ccdTopology.CcdCount))
            {
                var coreIds = ccdTopology.CoreIdsFor(ccdId);
                var text = _rankingByCcd.GetValueOrDefault(ccdId, "");
                if (string.IsNullOrWhiteSpace(text))
                {
                    rankingWasEmpty = true;
                    combinedRanking.AddRange(coreIds);
                }
                else if (TryParseRanking(coreIds, text, out var ccdRanking))
                {
                    combinedRanking.AddRange(ccdRanking);
                }
                else
                {
                    throw new InvalidOperationException(L["ranking_invalid"]);
                }
            }
            ranking = combinedRanking;
            if (rankingWasEmpty)
            {
                if (!await _interaction.ConfirmAsync(
                        L["ranking_empty_prompt"],
                        L["ranking_confirm_title"]))
                    return;
                UseMeasuredRanking = true;
                _awaitingMeasuredRanking = true;
                RaisePropertyChanged(nameof(RankingSummary));
            }

            await EnsureCpuProfileAvailableAsync(CancellationToken.None);
            await ValidateCurrentHardwareEnvironmentAsync(requireSelectedSensor: true);
            if (RequiresPhraseConfirmation &&
                !await _interaction.RequirePhraseAsync(
                    L["phrase_prompt"],
                    "I UNDERSTAND",
                    L["phrase_title"]))
                return;
            var windows = 136 * ccdTopology.CcdCount;
            var collected = CollectSettings();
            var minutes = Math.Ceiling(windows * collected.SampleWindowSeconds / 60d);
            var choice = await _interaction.ConfirmCalculationAsync(L["start_warning"], L["run_confirm_title"],
                collected.MeasureCurveSweep, L.Language == UiLanguage.ZhCn
                    ? $"本次追加曲线测量（{windows} 个窗口，仅采样约 {minutes} 分钟，另需等待稳定和切换频率）。取消勾选仍保留对齐和已有曲线。"
                    : $"Measure curves for this run ({windows} windows, ~{minutes} min of sampling plus settling and switching). Uncheck to skip the sweep and keep existing curves.");
            if (choice is not bool selection)
                return;
            measureCurves = selection;
        }
        finally
        {
            IsInitializing = false;
        }

        ResetRunState(ranking, rankingWasEmpty);
        IsBusy = true;
        _sessionCancellation = new CancellationTokenSource();
        var output = Path.Combine(
            ReportsRoot,
            $"session-{DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-" +
            Guid.NewGuid().ToString("N")[..8]);
        _lastReportDirectory = output;
        Exception? loggerError = null;

        try
        {
            StartStopwatch();
            Directory.CreateDirectory(ReportsRoot);
            Directory.CreateDirectory(LogsRoot);
            _logger = new SessionLogger(LogsRoot);
            var effectiveSettings = CollectSettings();
            await _settingsStore.SaveAsync(effectiveSettings, CancellationToken.None);
            effectiveSettings = effectiveSettings with { MeasureCurveSweep = measureCurves };
            await _logger.WriteAsync("info", "alignment_session_prepared");
            var mode =
                effectiveSettings.EnableVoltageLimitTest
                    ? CalculationMode.VoltageLimit
                    : CalculationMode.Alignment;
            var result = await RunCalculationAsync(
                effectiveSettings,
                ranking,
                selectedSensor,
                mode,
                _sessionCancellation.Token);
            ApplyCompletedSession(result);
            var fmaxSuffix = result.RestoredFmaxMhz is int verified
                ? L.Format("fmax_restored_suffix", verified)
                : "";
            var payload = ConfigurationPayload(effectiveSettings, rankingWasEmpty);
            ReportPaths paths;
            try
            {
                paths = await ReportWriter.WriteBundleAsync(result, output, payload, CancellationToken.None);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Hardware and local history were already finalized by the executor.
                _lastReportDirectory = null;
                await _interaction.ShowInformationAsync(
                    L.Format("report_export_failed", fmaxSuffix, error.Message), ProductInfo.DisplayName);
                await _logger.WriteAsync("error", "report_export_failed", new Dictionary<string, object?>
                {
                    ["exception_type"] = error.GetType().Name,
                    ["restored_fmax_mhz"] = result.RestoredFmaxMhz,
                });
                return;
            }
            await _logger.WriteAsync("info", "alignment_session_ended", new Dictionary<string, object?>
            {
                ["status"] = result.Status,
                ["restored_original_hardware_state"] =
                    result.RestoredOriginalHardwareState,
                ["restored_fmax"] = result.RestoredFmax,
                ["result_json"] = paths.Json,
            });
            var cancelled = result.Status == "cancelled";
            await _interaction.ShowInformationAsync(
                BuildSessionCompletionMessage(result, cancelled, fmaxSuffix, L),
                ProductInfo.DisplayName);
        }
        catch (Exception exception)
        {
            if (_logger is not null)
            {
                try
                {
                    await _logger.WriteAsync(
                        "error",
                        "alignment_session_failed",
                        new Dictionary<string, object?>
                        {
                            ["exception_type"] = exception.GetType().FullName,
                            ["message"] = exception.Message,
                            ["details"] = exception.ToString(),
                        });
                }
                catch (Exception logException)
                {
                    loggerError = logException;
                }
            }
            throw;
        }
        finally
        {
            StopStopwatch();
            if (_logger is not null)
            {
                try
                {
                    await _logger.DisposeAsync();
                }
                catch (Exception exception)
                {
                    loggerError = exception;
                }
                _logger = null;
            }
            _sessionCancellation?.Dispose();
            _sessionCancellation = null;
            IsBusy = false;
        }
        if (loggerError is not null)
            throw new IOException("Could not finish the session log.", loggerError);
    }

    internal static string BuildSessionCompletionMessage(
        AlignmentSessionResult result,
        bool cancelled,
        string fmaxSuffix,
        Localizer localizer)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(localizer);
        if (cancelled)
            return localizer.Format("session_cancelled", fmaxSuffix);

        return localizer.Format("session_complete", fmaxSuffix);
    }
    private async Task RunSmokeTestAsync()
    {
        LocalHistory.RequireClear();
        EnsureProductionActionsAllowed();
        if (!HardwareEnvironmentReady(requireComponents: true))
            return;
        await using var hardwareActivity =
            await BeginHardwareOperationAsync(CancellationToken.None);
        RyzenSmuCliBackend backend;
        IsInitializing = true;
        try
        {
            await ValidateCurrentHardwareEnvironmentAsync(requireSelectedSensor: false);
            if (RequiresPhraseConfirmation &&
                !await _interaction.RequirePhraseAsync(
                    L["phrase_prompt"],
                    "I UNDERSTAND",
                    L["phrase_title"]))
                return;
            backend = new RyzenSmuCliBackend(
                _settings.SmuBackend == SmuBackendKind.Arca ? ArcaSmuPath : LegacySmuPath,
                _smuCoreTopology ??
                    throw new InvalidOperationException(
                        "SMU hardware topology is unavailable."),
                true,
                _settings.SmuBackend == SmuBackendKind.Legacy,
                dotnetRoot: _dotnetRoot);
            await backend.ValidateTopologyAsync(CancellationToken.None);
        }
        finally
        {
            IsInitializing = false;
        }
        IsSmokeTestRunning = true;
        IsBusy = true;
        try
        {
            var initial = await backend.GetOffsetsAsync(CancellationToken.None);
            HardwareSafety.ValidateHardwareOffsets(initial);
            initial = new Dictionary<int, int>(initial);
            var initialText = string.Join(
                ", ",
                initial.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
            if (!await _interaction.ConfirmAsync(
                    L.Format("smoke_confirm", initialText),
                    L["smoke_confirm_title"]))
                return;
            LocalHistory.BeginChange("self_check", initial, null);
            Exception? checkError = null;
            try
            {
                var first = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
                if (!first.Success)
                    throw new BackendException(first.Error ?? "Smoke-test zero write failed.");
                await Task.Delay(TimeSpan.FromSeconds(2));
                var second = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
                if (!second.Success)
                    throw new BackendException(second.Error ?? "Smoke-test repeated zero write failed.");
            }
            catch (Exception exception)
            {
                checkError = exception;
            }

            var restoration = await HardwareRecovery.RestoreOffsetsAsync(
                backend,
                initial);
            if (!restoration.Success)
            {
                var restoreError = new BackendException(
                    restoration.Error ?? "Smoke-test original CO restoration failed.");
                throw checkError is null
                    ? restoreError
                    : new AggregateException(
                        "The live hardware tuning check failed and the original CO state could not be restored.",
                        checkError,
                        restoreError);
            }
            LocalHistory.FinishChange();
            if (checkError is not null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(checkError).Throw();
            await _interaction.ShowInformationAsync(
                L.Format("smoke_complete", initialText),
                L["smoke_confirm_title"]);
        }
        finally
        {
            IsBusy = false;
            IsSmokeTestRunning = false;
        }
    }

    private void StopAlignment() => _sessionCancellation?.Cancel();

    internal void ApplyEngineEvent(UiCalculationEvent message)
    {
        object? Value(string key) => message.Data.GetValueOrDefault(key);
        int Int(string key) => Convert.ToInt32(Value(key), CultureInfo.InvariantCulture);
        double Double(string key) => Convert.ToDouble(Value(key), CultureInfo.InvariantCulture);
        bool Bool(string key) => Convert.ToBoolean(Value(key), CultureInfo.InvariantCulture);
        string String(string key) =>
            Convert.ToString(Value(key), CultureInfo.InvariantCulture) ?? "";
        if (message.Data.TryGetValue("ccd_id", out var ccdValue) &&
            ccdValue is not null)
        {
            var eventCcd = Convert.ToInt32(ccdValue, CultureInfo.InvariantCulture);
            if (eventCcd >= 0 && eventCcd < (_ccdTopology?.CcdCount ?? 1))
                SelectCcdCore(eventCcd);
        }
        switch (message.Name)
        {
            case "state_changed":
                PhaseText = TranslateState(String("state"));
                break;
            case "core_started":
                CurrentCoreText = L.Language == UiLanguage.ZhCn
                    ? $"核心 {Int("core_id")}"
                    : $"Core {Int("core_id")}";
                break;
            case "candidate_started":
                var candidateCore = Int("core_id");
                var candidateOffset = Int("offset");
                var candidateReference = Double("reference_voltage_v");
                var candidateRow = CoreRows.FirstOrDefault(row => row.CoreId == candidateCore);
                if (candidateRow is not null)
                {
                    candidateRow.TestCo = candidateOffset;
                    candidateRow.Status = _reverseSearchCoreId == candidateCore
                        ? L["reverse_search"]
                        : L["testing"];
                }
                CurrentCoText = candidateOffset.ToString(CultureInfo.InvariantCulture);
                ReferenceVoltageText = candidateReference > 0
                    ? $"{candidateReference:F4} V"
                    : "—";
                break;
            case "inherited_start_used":
                var inheritedCore = Int("core_id");
                var inheritedOffset = Int("inherited_offset");
                var inheritedRow = CoreRows.FirstOrDefault(row => row.CoreId == inheritedCore);
                if (inheritedRow is not null)
                {
                    inheritedRow.TestCo = inheritedOffset;
                    inheritedRow.Status = L["inherited_start"];
                }
                PhaseText = L.Language == UiLanguage.ZhCn
                    ? $"继承加速  核心 {inheritedCore} 从 CO {inheritedOffset} 开始"
                    : $"Inherited acceleration  core {inheritedCore} starts at CO {inheritedOffset}";
                break;
            case "inherited_start_reversed":
                var reversedCore = Int("core_id");
                var reversedOffset = Int("inherited_offset");
                _reverseSearchCoreId = reversedCore;
                var reversedRow = CoreRows.FirstOrDefault(row => row.CoreId == reversedCore);
                if (reversedRow is not null)
                {
                    reversedRow.TestCo = reversedOffset;
                    reversedRow.Status = L["start_too_deep"];
                }
                PhaseText = L.Language == UiLanguage.ZhCn
                    ? $"继承 CO {reversedOffset} 过深  核心 {reversedCore} 正在向 0 回溯"
                    : $"Inherited CO {reversedOffset} was too deep  core {reversedCore} is searching back toward 0";
                break;
            case "layout_verified":
                if (Value("offsets") is IReadOnlyDictionary<int, int> offsets)
                    foreach (var pair in offsets)
                    {
                        var layoutRow = CoreRows.FirstOrDefault(item => item.CoreId == pair.Key);
                        if (layoutRow is not null)
                            layoutRow.CurrentCo = pair.Value;
                    }
                break;
            case "baseline_completed":
                var baselineCore = Int("core_id");
                var baselineVoltage = Double("voltage_v");
                var baselineRow = CoreRows.FirstOrDefault(row => row.CoreId == baselineCore);
                if (baselineRow is not null)
                {
                    baselineRow.CurrentCo = 0;
                    baselineRow.TestCo = 0;
                    baselineRow.MeasuredVoltage = baselineVoltage;
                    baselineRow.ReferenceVoltage = null;
                    baselineRow.VoltageDelta = null;
                    baselineRow.Status = L["baseline_complete"];
                }
                PhaseText = L.Format(
                    "baseline_progress",
                    Int("scanned_cores"),
                    Int("total_cores"));
                CurrentVoltageText = $"{baselineVoltage:F4} V";
                break;
            case "ranking_updated":
                if (Value("ranking") is int[] measuredRanking)
                {
                    var measuredCcd = Int("ccd_id");
                    var automaticRanking = _awaitingMeasuredRanking;
                    ApplyRanking(measuredRanking, measured: true, measuredCcd);
                    if (automaticRanking)
                    {
                        _rankingByCcd[measuredCcd] = string.Join(",", measuredRanking);
                        if (SelectedCcdId == measuredCcd)
                        {
                            _rankingText = _rankingByCcd[measuredCcd];
                            RaisePropertyChanged(nameof(RankingText));
                        }
                        if (measuredCcd == (_ccdTopology?.CcdCount ?? 1) - 1)
                        {
                            _awaitingMeasuredRanking = false;
                            _ = SaveMeasuredRankingAsync();
                        }
                    }
                    _rankingSummaryOverride = L.Format(
                        "measured_ranking_summary",
                        string.Join(",", measuredRanking));
                    RaisePropertyChanged(nameof(RankingSummary));
                    SortRows();
                }
                break;
            case "reference_selected":
                var selectedReferenceCcd = Int("ccd_id");
                var referenceCore = Int("core_id");
                var selectedReference = Double("voltage_v");
                foreach (var resultRow in CoreRows.Where(
                             row => row.CcdId == selectedReferenceCcd))
                {
                    resultRow.ClearReference();
                    resultRow.ReferenceVoltage = selectedReference;
                    resultRow.VoltageDelta = resultRow.MeasuredVoltage is null
                        ? null
                        : resultRow.MeasuredVoltage - selectedReference;
                }
                ReferenceVoltageText = $"{selectedReference:F4} V";
                var referenceRow = CoreRows.FirstOrDefault(row => row.CoreId == referenceCore);
                if (referenceRow is not null)
                    referenceRow.MarkAsReference(L["reference"]);
                PhaseText = L.Format(
                    "reference_locked",
                    referenceCore,
                    Int("original_rank"));
                CurrentCoreText = L.Language == UiLanguage.ZhCn
                    ? $"核心 {referenceCore}"
                    : $"Core {referenceCore}";
                break;
            case "voltage_updated":
                var voltageCore = Int("core_id");
                var voltageOffset = Int("offset");
                var voltage = Double("voltage_v");
                var reference = Double("reference_voltage_v");
                var voltageRow = CoreRows.FirstOrDefault(row => row.CoreId == voltageCore);
                if (voltageRow is not null)
                {
                    voltageRow.TestCo = voltageOffset;
                    voltageRow.MeasuredVoltage = voltage;
                    voltageRow.ReferenceVoltage = reference > 0 ? reference : null;
                    voltageRow.VoltageDelta = reference > 0 ? voltage - reference : null;
                }
                CurrentCoText = voltageOffset.ToString(CultureInfo.InvariantCulture);
                CurrentVoltageText = $"{voltage:F4} V";
                ReferenceVoltageText = reference > 0 ? $"{reference:F4} V" : "—";
                VoltageDeltaText = reference > 0
                    ? $"{(voltage - reference) * 1000:+0.0;-0.0;+0.0} mV"
                    : "—";
                SampleProgressText = $"{Int("sample_count")} / {Int("required_samples")}";
                break;
            case "workload_started":
                LightLoadText = L["running"];
                break;
            case "core_completed":
                var row = CoreRows.First(item => item.CoreId == Int("core_id"));
                if (_reverseSearchCoreId == row.CoreId)
                    _reverseSearchCoreId = null;
                row.TestCo = Int("result_offset");
                row.MeasuredVoltage = Double("measured_voltage_v");
                row.ReferenceVoltage = Double("reference_voltage_v");
                row.VoltageDelta = Double("voltage_delta_v");
                row.Status = TranslateStatus(
                    Convert.ToString(Value("status"), CultureInfo.InvariantCulture) ?? "");
                Progress = (int)Math.Round(
                    Int("completed_cores") / (double)Int("total_cores") * 100);
                CurrentCoText = row.TestCo.Value.ToString(CultureInfo.InvariantCulture);
                CurrentVoltageText = row.MeasuredVoltageText;
                ReferenceVoltageText = row.ReferenceVoltageText;
                VoltageDeltaText = row.VoltageDeltaText;
                SampleProgressText = L.Format(
                    "core_progress",
                    Int("completed_cores"),
                    Int("total_cores"));
                break;
            case "default_profile_started":
                PhaseText = L["measuring_default_reference"];
                break;
            case "voltage_profile_started":
                var profileCcd = Int("ccd_id");
                var targetVoltage = Double("target_voltage_v");
                foreach (var profileRow in CoreRows.Where(
                             row => row.CcdId == profileCcd))
                {
                    profileRow.TestCo = null;
                    profileRow.MeasuredVoltage = null;
                    profileRow.ReferenceVoltage = targetVoltage;
                    profileRow.VoltageDelta = null;
                    profileRow.Status = L["waiting"];
                }
                ReferenceVoltageText = $"{targetVoltage:F2} V";
                PhaseText = L.Format("building_target_profile", targetVoltage);
                break;
            case "profile_candidate_started":
                var profileCore = Int("core_id");
                var profileOffset = Int("offset");
                var profileTarget = Double("target_voltage_v");
                var profileCandidateRow = CoreRows.FirstOrDefault(row => row.CoreId == profileCore);
                if (profileCandidateRow is not null)
                {
                    profileCandidateRow.TestCo = profileOffset;
                    profileCandidateRow.Status = L["testing"];
                }
                CurrentCoreText = L.Language == UiLanguage.ZhCn
                    ? $"核心 {profileCore}"
                    : $"Core {profileCore}";
                CurrentCoText = profileOffset.ToString(CultureInfo.InvariantCulture);
                PhaseText = L.Format("testing_target_core", profileTarget, profileCore);
                break;
            case "voltage_profile_core_completed":
                var completedProfileCore = Int("core_id");
                var completedProfileTarget = Double("target_voltage_v");
                var completedProfileRow = CoreRows.First(row => row.CoreId == completedProfileCore);
                completedProfileRow.TestCo = Int("result_offset");
                completedProfileRow.ReferenceVoltage = completedProfileTarget;
                if (Value("measured_voltage_v") is not null)
                {
                    completedProfileRow.MeasuredVoltage = Double("measured_voltage_v");
                    completedProfileRow.VoltageDelta =
                        completedProfileRow.MeasuredVoltage - completedProfileTarget;
                }
                completedProfileRow.Status = TranslateStatus(String("status"));
                SampleProgressText = L.Format(
                    "core_progress",
                    Int("completed_cores"),
                    Int("total_cores"));
                break;
            case "zero_offset_baseline_started":
                CurrentCoText = "0";
                PhaseText = L["zero_offset_baseline"];
                break;
            case "zero_offset_baseline_ccd_started":
                CurrentCoreText = L.Language == UiLanguage.ZhCn
                    ? $"核心 {Int("core_id")}"
                    : $"Core {Int("core_id")}";
                CurrentCoText = "0";
                PhaseText = L.Format(
                    "zero_offset_baseline_ccd",
                    Int("ccd_id"));
                break;
            case "zero_offset_baseline_ccd_completed":
                CurrentVoltageText = $"{Double("voltage_v"):F4} V";
                break;
            case "zero_offset_baseline_completed":
                PhaseText = L["zero_offset_baseline_complete"];
                break;
            case "voltage_limit_aligned_start_completed":
                if (Value("profile") is VoltageProfileResult alignedProfile)
                {
                    AddProfile(alignedProfile);
                    PhaseText = L.Format(
                        "aligned_profile_complete",
                        alignedProfile.TargetVoltageV);
                }
                break;
            case "voltage_profile_completed":
                if (Value("profile") is VoltageProfileResult profile)
                {
                    AddProfile(profile);
                    PhaseText = profile.IsDefaultProfile
                        ? L.Format("default_reference_voltage", profile.TargetVoltageV)
                        : L.Format("target_profile_complete", profile.TargetVoltageV);
                }
                break;
            case "fmax_saved":
                TestFmaxText = $"{Int("target_fmax_mhz")} MHz";
                PhaseText = L.Format(
                    "original_fmax_recorded",
                    Int("pre_run_fmax_mhz"));
                break;
            case "fmax_applied":
                TestFmaxText = $"{Int("target_fmax_mhz")} MHz";
                PhaseText = L.Format("test_fmax_applied", Int("target_fmax_mhz"));
                break;
            case "fmax_restore_started":
                PhaseText = L.Format(
                    "restoring_target_fmax",
                    Int("restore_target_fmax_mhz"));
                break;
            case "fmax_restore_completed":
                TestFmaxText = Bool("success")
                    ? TestFmaxText + Environment.NewLine +
                      L.Format("restored_to_fmax", Int("restored_actual_fmax_mhz"))
                    : L["restore_failed"];
                break;
            case "restore_started":
                PhaseText = L["restoring_all"];
                LightLoadText = L["stopped"];
                foreach (var restoringRow in CoreRows)
                    restoringRow.Status = L["restoring"];
                break;
            case "restore_completed":
                var restored = Bool("success");
                PhaseText = restored ? L["all_cores_zero"] : L["restore_failed"];
                if (restored &&
                    Value("offsets") is IReadOnlyDictionary<int, int> restoredOffsets)
                    ApplyRestoredOffsets(restoredOffsets);
                break;
        }
    }

    internal void PrepareLiveStateForScreenshot()
    {
        EnsureScreenshotPreviewMode();
        if (CoreRows.Count < 3)
            return;
        var offsets = CoreRows.ToDictionary(row => row.CoreId, _ => MinimumCoOffset);
        offsets[2] = -12;
        ApplyEngineEvent(new UiCalculationEvent(
            "layout_verified",
            new Dictionary<string, object?> { ["offsets"] = offsets }));
        ApplyEngineEvent(new UiCalculationEvent(
            "baseline_completed",
            new Dictionary<string, object?>
            {
                ["core_id"] = 0,
                ["voltage_v"] = 1.2250,
                ["scanned_cores"] = 1,
                ["total_cores"] = CoreRows.Count,
            }));
        ApplyEngineEvent(new UiCalculationEvent(
            "reference_selected",
            new Dictionary<string, object?>
            {
                ["core_id"] = 0,
                ["voltage_v"] = 1.2250,
                ["original_rank"] = 1,
            }));
        ApplyEngineEvent(new UiCalculationEvent(
            "candidate_started",
            new Dictionary<string, object?>
            {
                ["core_id"] = 2,
                ["offset"] = -12,
                ["reference_voltage_v"] = 1.2250,
            }));
        ApplyEngineEvent(new UiCalculationEvent(
            "voltage_updated",
            new Dictionary<string, object?>
            {
                ["core_id"] = 2,
                ["offset"] = -12,
                ["voltage_v"] = 1.2184,
                ["reference_voltage_v"] = 1.2250,
                ["sample_count"] = 8,
                ["required_samples"] = 21,
            }));
        Progress = 38;
        ElapsedText = "00:03:21";
    }

    internal void PrepareCompletedStateForScreenshot()
    {
        EnsureScreenshotPreviewMode();
        var headers = new[] { "1.2250V", "1.2000V", "1.1800V" };
        foreach (var header in headers)
            RegisterProfileHeader(SelectedCcdId, header);
        for (var index = 0; index < CoreRows.Count; index++)
        {
            var row = CoreRows[index];
            row.SetProfile(headers[0], index == 0 ? 0 : -Math.Min(index * 4 + 2, 40));
            row.SetProfile(headers[1], -Math.Min(index * 4 + 6, 40));
            row.SetProfile(headers[2], -Math.Min(index * 4 + 11, 40));
            row.Status = L["matched"];
        }
        PhaseText = L["completed"];
        Progress = 100;
        ResultStatusVisible = false;
    }

    private void EnsureScreenshotPreviewMode()
    {
        if (!IsScreenshotMode)
        {
            throw new InvalidOperationException(
                "Preview state is available only in screenshot mode.");
        }
    }

    private async Task SaveMeasuredRankingAsync()
    {
        var combined = CombinedRankingOrEmpty();
        _settings = CollectSettings() with
        {
            CoreRanking = combined,
            UseMeasuredRanking = true,
        };
        try
        {
            await _settingsStore.SaveAsync(_settings, CancellationToken.None);
        }
        catch (Exception)
        {
            _rankingSummaryOverride = L.Format(
                "ranking_save_failed",
                string.Join(",", combined));
            RaisePropertyChanged(nameof(RankingSummary));
        }
    }

    private void ApplyCompletedSession(AlignmentSessionResult session)
    {
        PhaseText = session.Status == "cancelled" ? L["stopped"] : L["completed"];
        CurrentCoreText = L["all"];
        CurrentCoText = "—";
        Progress = 100;
        SampleProgressText = "100%";
        LightLoadText = L["stopped"];
        if (session.RestoredOriginalHardwareState)
            ApplyRestoredOffsets(session.RestoredOffsets);
        foreach (var result in session.Results)
        {
            var row = CoreRows.First(item => item.CoreId == result.PhysicalCoreId);
            row.Rank = result.QualityRank;
            row.SetBaseType(result.IsGoldCore
                ? L[UseMeasuredRanking ? "measured_gold" : "gold_core"]
                : result.IsSilverCore
                    ? L[UseMeasuredRanking ? "measured_silver" : "silver_core"]
                    : L["normal"]);
            row.TestCo = result.CalculatedOffset;
            row.MeasuredVoltage = result.MeasuredVoltageV;
            row.ReferenceVoltage = result.ReferenceVoltageV;
            row.VoltageDelta = result.VoltageDeltaV;
            row.Status = TranslateStatus(MatchStatusValues.ToWireValue(result.Status));
        }
        foreach (var profile in session.VoltageProfiles)
            AddProfile(profile);
        SortRows();
        ResultStatusVisible = false;
    }

    private void ApplyRestoredOffsets(IReadOnlyDictionary<int, int> offsets)
    {
        foreach (var pair in offsets)
        {
            var row = CoreRows.FirstOrDefault(item => item.CoreId == pair.Key);
            if (row is not null)
                row.CurrentCo = pair.Value;
        }
        var distinctOffsets = offsets.Values.Distinct().Take(2).ToArray();
        CurrentCoText = distinctOffsets.Length == 1
            ? distinctOffsets[0].ToString(CultureInfo.InvariantCulture)
            : "—";
    }

    private void AddProfile(VoltageProfileResult profile)
    {
        var header = $"{profile.TargetVoltageV:F4}V";
        RegisterProfileHeader(profile.CcdId, header);
        foreach (var result in profile.Results)
            CoreRows.First(row => row.CoreId == result.PhysicalCoreId)
                .SetProfile(header, result.Offset);
    }

    private void RegisterProfileHeader(int ccdId, string header)
    {
        if (!_profileHeadersByCcd.TryGetValue(ccdId, out var headers))
        {
            headers = [];
            _profileHeadersByCcd[ccdId] = headers;
        }
        if (!headers.Contains(header, StringComparer.Ordinal))
            headers.Add(header);
        if (ccdId != SelectedCcdId ||
            ProfileHeaders.Contains(header, StringComparer.Ordinal))
            return;
        ProfileHeaders.Add(header);
        ProfileColumnAdded?.Invoke(this, header);
    }

    private void RefreshProfileColumnsForSelectedCcd()
    {
        ProfileHeaders.Clear();
        ProfileColumnsReset?.Invoke(this, EventArgs.Empty);
        if (!_profileHeadersByCcd.TryGetValue(SelectedCcdId, out var headers))
            return;
        foreach (var header in headers)
        {
            ProfileHeaders.Add(header);
            ProfileColumnAdded?.Invoke(this, header);
        }
    }

    private ProductSettings CollectSettings()
    {
        var ranking = CombinedRankingOrEmpty();
        var hasRanking = ranking.Count != 0;
        var hasDetectedHardware =
            _system?.IsWindows == true &&
            _smuCoreTopology is not null &&
            _hardwareCpu is not null &&
            _hardwareCcdTopology is not null;
        var rankingEnvironmentId = hasRanking &&
                                   hasDetectedHardware
            ? WindowsSystemProbe.ComputeEnvironmentIdentity(
                _system!,
                _hardwareCpu!,
                _hardwareCcdTopology!)
            : "";
        return _settings with
        {
            SelectedSensorId = hasDetectedHardware && SelectedSensor is not null
                ? SelectedSensor.SensorId
                : _settings.SelectedSensorId,
            SelectedHardwareId = hasDetectedHardware && SelectedSensor is not null
                ? SelectedSensor.HardwareId
                : _settings.SelectedHardwareId,
            SelectedSensorName = hasDetectedHardware && SelectedSensor is not null
                ? SelectedSensor.SensorName
                : _settings.SelectedSensorName,
            CoreRanking = hasDetectedHardware
                ? hasRanking ? ranking : []
                : _settings.CoreRanking,
            RankingEnvironmentId = hasDetectedHardware
                ? rankingEnvironmentId
                : _settings.RankingEnvironmentId,
            UseInternalWorkload = UseInternalWorkload,
            UseMeasuredRanking = UseMeasuredRanking,
            SamplingPreset = SelectedSamplingPreset,
            EnableVoltageLimitTest = EnableVoltageLimitTest,
            CoFloorPreset = SelectedCoFloorPreset,
            MinimumCoOffset = MinimumCoOffset,
        };
    }

    private async Task LogLocalFailureAsync(
        string stage,
        string subsystem,
        string code,
        bool blocking,
        Exception? exception = null,
        string? detail = null,
        IReadOnlyDictionary<string, string>? additionalContext = null)
    {
        if (!blocking ||
            !AllowsProductionActions(IsScreenshotMode))
            return;
        try
        {
            if (_logger is null)
            {
                // No calculation session exists during startup. Avoid recording raw helper
                // output (paths, hardware details) in the preflight log.
                var diagnostics = new ApplicationAuditWriter(Path.Combine(LogsRoot, "diagnostics.jsonl"));
                await diagnostics.WriteAsync(code, false, new Dictionary<string, object?>
                {
                    ["stage"] = stage,
                    ["component"] = subsystem,
                }, CancellationToken.None);
            }
            else
                await _logger.WriteAsync("error", code, new Dictionary<string, object?>
                {
                    ["stage"] = stage,
                    ["component"] = subsystem,
                    ["detail"] = detail ?? exception?.Message,
                });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ObjectDisposedException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error.Message);
        }
    }

    internal static bool AllowsProductionActions(
        bool isScreenshotMode) =>
        !isScreenshotMode;

    internal void EnsureProductionActionsAllowed()
    {
        if (!ProductionActionsAllowed)
        {
            throw new InvalidOperationException(
                "Production actions are unavailable in screenshot mode.");
        }
    }

    private Dictionary<string, object?> ConfigurationPayload(
        ProductSettings settings,
        bool automaticRanking)
    {
        return new Dictionary<string, object?>
        {
            ["mode"] = "hardware",
            ["calculation_location"] = "local",
            ["measure_curve_sweep"] = settings.MeasureCurveSweep,
            ["fmax_hardware_available"] = _applicationFmaxAvailable,
            ["catalog_standard_fmax_available"] = FmaxAvailable,
            ["catalog_standard_fmax_mhz"] = _cpuProfile?.FmaxMhz,
            ["client_requested_fmax_mhz"] = null,
            ["ccd_count"] = _ccdTopology?.CcdCount,
            ["core_to_ccd"] = _ccdTopology?.PhysicalCoreToCcd,
            ["input_core_ranking"] = settings.CoreRanking,
            ["ranking_input_mode"] = automaticRanking
                ? "automatic_measured"
                : "manual",
            ["internal_workload_requested"] = settings.UseInternalWorkload,
            ["final_offsets_applied"] = false,
        };
    }

    private static string EnumWireValue<T>(T value)
        where T : struct, Enum =>
        string.Concat(value.ToString().Select((character, index) =>
            index > 0 && char.IsUpper(character)
                ? "_" + char.ToLowerInvariant(character)
                : char.ToLowerInvariant(character).ToString()));

    private static bool TryParseRanking(
        IReadOnlyList<int> expectedCoreIds,
        string text,
        out IReadOnlyList<int> ranking)
    {
        var parsed = text
            .Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
                ? (int?)id
                : null)
            .ToArray();
        if (parsed.Any(value => value is null))
        {
            ranking = [];
            return false;
        }
        var values = parsed.Select(value => value!.Value).ToArray();
        var valid = values.Length == expectedCoreIds.Count &&
                    values.Distinct().Count() == expectedCoreIds.Count &&
                    values.Order().SequenceEqual(expectedCoreIds.Order());
        ranking = valid ? values : [];
        return valid;
    }

    private List<int> CombinedRankingOrEmpty()
    {
        if (_ccdTopology is null)
            return [];
        var combined = new List<int>();
        foreach (var ccdId in Enumerable.Range(0, _ccdTopology.CcdCount))
        {
            if (!TryParseRanking(
                    _ccdTopology.CoreIdsFor(ccdId),
                    _rankingByCcd.GetValueOrDefault(ccdId, ""),
                    out var ranking))
                return [];
            combined.AddRange(ranking);
        }
        return combined;
    }

    private void ResetCoreRows()
    {
        CoreRows.Clear();
        if (_ccdTopology is null)
        {
            VisibleCoreRows.Clear();
            return;
        }
        foreach (var ccdId in Enumerable.Range(0, _ccdTopology.CcdCount))
        {
            var coreIds = _ccdTopology.CoreIdsFor(ccdId);
            var hasRanking = TryParseRanking(
                coreIds,
                _rankingByCcd.GetValueOrDefault(ccdId, ""),
                out var ranking);
            foreach (var core in coreIds)
            {
                var rank = hasRanking
                    ? ranking.ToList().IndexOf(core) + 1
                    : coreIds.ToList().IndexOf(core) + 1;
                var row = new CoreResultRow
                {
                    CoreId = core,
                    CcdId = ccdId,
                    Rank = rank,
                    Status = L["waiting"],
                };
                row.SetBaseType(!hasRanking
                    ? L["pending_core"]
                    : ccdId == 0 && rank == 1
                        ? L["gold_core"]
                        : ccdId == 0 && rank == 2
                            ? L["silver_core"]
                            : L["normal"]);
                CoreRows.Add(row);
            }
        }
        SortRows();
    }

    private void ResetRunState(IReadOnlyList<int> ranking, bool rankingPendingMeasurement)
    {
        ResetProfileState();
        ResultStatusVisible = true;
        _reverseSearchCoreId = null;
        var ranksByCcd = new Dictionary<int, int>();
        foreach (var coreId in ranking)
        {
            var row = CoreRows.First(item => item.CoreId == coreId);
            var rank = ranksByCcd.GetValueOrDefault(row.CcdId) + 1;
            ranksByCcd[row.CcdId] = rank;
            row.Rank = rank;
            row.SetBaseType(rankingPendingMeasurement
                ? L["pending_core"]
                : row.CcdId == 0 && rank == 1
                    ? L["gold_core"]
                    : row.CcdId == 0 && rank == 2
                        ? L["silver_core"]
                        : L["normal"]);
            row.CurrentCo = 0;
            row.TestCo = null;
            row.MeasuredVoltage = null;
            row.ReferenceVoltage = null;
            row.VoltageDelta = null;
            row.Status = L["waiting"];
            row.Profiles.Clear();
        }
        PhaseText = L["running"];
        CurrentCoreText = "—";
        CurrentCoText = "—";
        CurrentVoltageText = "—";
        ReferenceVoltageText = "—";
        VoltageDeltaText = "—";
        SampleProgressText = "0%";
        LightLoadText = L["running"];
        TestFmaxText = $"{SelectedFmaxMhz} MHz";
        Progress = 0;
        SortRows();
    }

    private void ResetProfileState()
    {
        _profileHeadersByCcd.Clear();
        ProfileHeaders.Clear();
        ProfileColumnsReset?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyRanking(
        IReadOnlyList<int> ranking,
        bool measured,
        int ccdId)
    {
        for (var index = 0; index < ranking.Count; index++)
        {
            var row = CoreRows.First(item => item.CoreId == ranking[index]);
            row.Rank = index + 1;
            row.SetBaseType(ccdId == 0 && index == 0
                ? L[measured ? "measured_gold" : "gold_core"]
                : ccdId == 0 && index == 1
                    ? L[measured ? "measured_silver" : "silver_core"]
                    : L["normal"]);
        }
        SortRows();
    }

    private void SortRows()
    {
        var ordered = ResultOrder == "core"
            ? CoreRows.OrderBy(row => row.CcdId).ThenBy(row => row.CoreId).ToArray()
            : CoreRows.OrderBy(row => row.CcdId).ThenBy(row => row.Rank).ToArray();
        for (var index = 0; index < ordered.Length; index++)
            CoreRows.Move(CoreRows.IndexOf(ordered[index]), index);
        RefreshVisibleCoreRows();
    }

    private void RefreshVisibleCoreRows()
    {
        VisibleCoreRows.Clear();
        foreach (var row in CoreRows.Where(row => row.CcdId == SelectedCcdId))
            VisibleCoreRows.Add(row);
    }

    private void PopulateChoices()
    {
        SamplingChoices.Clear();
        SamplingChoices.Add(new(SamplingPreset.Fast, L["fast"]));
        SamplingChoices.Add(new(SamplingPreset.Standard, L["standard"]));
        SamplingChoices.Add(new(SamplingPreset.Precise, L["precise"]));
        SamplingChoices.Add(new(SamplingPreset.Custom, L["custom"]));
        CoFloorChoices.Clear();
        CoFloorChoices.Add(new(CoFloorPreset.Low, L["low"]));
        CoFloorChoices.Add(new(CoFloorPreset.Medium, L["medium"]));
        CoFloorChoices.Add(new(CoFloorPreset.High, L["high"]));
        CoFloorChoices.Add(new(CoFloorPreset.Custom, L["custom"]));
        ResultOrderChoices.Clear();
        ResultOrderChoices.Add(new("quality", L["quality_order"]));
        ResultOrderChoices.Add(new("core", L["core_order"]));
    }

    private void ApplySettingsToView()
    {
        RankingText = string.Join(",", _settings.CoreRanking);
        _selectedSamplingPreset = _settings.SamplingPreset;
        _selectedCoFloorPreset = _settings.CoFloorPreset;
        _minimumCoOffset = _settings.MinimumCoOffset;
        _useInternalWorkload = _settings.UseInternalWorkload;
        _useMeasuredRanking = _settings.UseMeasuredRanking;
        _enableVoltageLimitTest = _settings.EnableVoltageLimitTest;
        RaisePropertyChanged(nameof(SelectedSamplingPreset));
        RaisePropertyChanged(nameof(SelectedCoFloorPreset));
        RaisePropertyChanged(nameof(MinimumCoOffset));
        RaisePropertyChanged(nameof(UseInternalWorkload));
        RaisePropertyChanged(nameof(UseMeasuredRanking));
        RaisePropertyChanged(nameof(EnableVoltageLimitTest));
        RaisePropertyChanged(nameof(MinimumCoOffset));
        RaisePropertyChanged(nameof(SamplingSummary));
        RaisePropertyChanged(nameof(SearchSummary));
    }

    private string TranslateState(string state) => state switch
    {
        "idle" => L["idle"],
        "preflight" => L.Language == UiLanguage.ZhCn ? "运行前检查" : "Preflight checks",
        "saving_initial_state" => L.Language == UiLanguage.ZhCn ? "读取当前设置" : "Reading current settings",
        "resetting_to_zero" => L.Language == UiLanguage.ZhCn ? "全部核心归零" : "Resetting all cores to zero",
        "starting_sensor" => L.Language == UiLanguage.ZhCn ? "启动电压传感器" : "Starting voltage sensor",
        "calibrating_sensor" => L.Language == UiLanguage.ZhCn ? "校准电压传感器" : "Calibrating voltage sensor",
        "ranking_cores" => L.Language == UiLanguage.ZhCn ? "载入核心排名" : "Loading core ranking",
        "starting_workload" => L.Language == UiLanguage.ZhCn ? "启动轻负载" : "Starting light load",
        "completed" => L["completed"],
        "cancelled" => L["stopped"],
        "failed" => L["failed"],
        "restoring_zero" =>
            L.Language == UiLanguage.ZhCn
                ? "恢复硬件设置"
                : "Restoring hardware settings",
        "measuring_reference" => L.Language == UiLanguage.ZhCn ? "测量参考电压" : "Measuring reference voltage",
        "testing_core" => L.Language == UiLanguage.ZhCn ? "测试当前核心" : "Testing current core",
        "applying_candidate" => L.Language == UiLanguage.ZhCn ? "写入候选 CO" : "Applying candidate CO",
        "sampling" => L.Language == UiLanguage.ZhCn ? "采集电压样本" : "Collecting voltage samples",
        "settling" => L.Language == UiLanguage.ZhCn ? "等待电压稳定" : "Waiting for voltage to settle",
        "evaluating" => L.Language == UiLanguage.ZhCn ? "比较参考电压" : "Comparing reference voltage",
        "saving_result" => L.Language == UiLanguage.ZhCn ? "保存核心结果" : "Saving core result",
        "exporting" => L.Language == UiLanguage.ZhCn ? "导出结果" : "Exporting results",
        _ => state.Replace('_', ' '),
    };

    private string TranslateStatus(string status) =>
        status is "matched" or "nearest_match" or "limit_reached" or
            "measurement_unstable" or "sensor_failure" or "cancelled" or "failed"
            ? L[status]
            : status.Replace('_', ' ');

    private void StartStopwatch()
    {
        _stopwatch = Stopwatch.StartNew();
        _stopwatchTimer = new System.Threading.Timer(
            _ => _uiContext.Post(_ =>
            {
                if (_stopwatch is not null)
                    ElapsedText = _stopwatch.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
            }, null),
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(1));
    }

    private void StopStopwatch()
    {
        _stopwatchTimer?.Dispose();
        _stopwatchTimer = null;
        _stopwatch?.Stop();
        if (_stopwatch is not null)
            ElapsedText = _stopwatch.Elapsed.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
        _stopwatch = null;
    }

    private void HandleCommandError(Exception exception)
    {
        if (exception is OperationCanceledException)
            return;
        _ = ReportCommandFailureAsync("command", exception);
        _ = _interaction.ShowErrorAsync(exception.Message, L["error"]);
    }

    private Task ReportCommandFailureAsync(
        string stage,
        Exception exception)
    {
        var message = exception.Message;
        var (subsystem, code) =
            exception is SensorException
                ? ("voltage", "voltage_operation_failed")
                : exception is HardwareConfigurationApplyException ||
                  message.Contains("verification", StringComparison.OrdinalIgnoreCase) ||
                  message.Contains("read-back", StringComparison.OrdinalIgnoreCase)
                    ? ("write_verification", "hardware_write_verification_failed")
                    : message.Contains("workload", StringComparison.OrdinalIgnoreCase)
                        ? ("workload", "workload_operation_failed")
                        : message.Contains("FMax", StringComparison.OrdinalIgnoreCase)
                            ? ("fmax", "fmax_operation_failed")
                            : exception is BackendException
                                ? ("smu", "smu_operation_failed")
                                : ("preflight", "command_preflight_failed");
        return LogLocalFailureAsync(
            stage,
            subsystem,
            code,
            blocking: true,
            exception);
    }

    private bool RequiresPhraseConfirmation =>
        !_settings.AdvancedModeEnabled;

    private bool IsCompatibleResultCandidate(ResultApplicationCandidate candidate)
    {
        if (_hardwareCpu is null ||
            _smuCoreTopology is null ||
            _hardwareCcdTopology is null)
            return false;
        return string.Equals(
                   candidate.CpuManufacturer.Trim(),
                   _hardwareCpu.Manufacturer.Trim(),
                   StringComparison.OrdinalIgnoreCase) &&
               string.Equals(
                   candidate.CpuModel.Trim(),
                   _hardwareCpu.Model.Trim(),
                   StringComparison.OrdinalIgnoreCase) &&
               candidate.PhysicalCoreCount == _hardwareCpu.PhysicalCoreCount &&
               candidate.CcdCount == _hardwareCcdTopology.CcdCount &&
               candidate.Offsets.Keys.Order().SequenceEqual(
                   _smuCoreTopology.PhysicalCoreIds) &&
               candidate.CoreToCcd.OrderBy(pair => pair.Key).SequenceEqual(
                   _hardwareCcdTopology.PhysicalCoreToCcd.OrderBy(pair => pair.Key));
    }

    private void ValidateApplicationConfigurationCompatibility(
        AppliedConfiguration configuration)
    {
        if (_system is null || _hardwareCpu is null || _hardwareCcdTopology is null)
            throw new InvalidOperationException(L["hardware_requirements"]);
        try
        {
            ApplicationConfigurationCompatibility.Validate(
                configuration,
                _system,
                _hardwareCpu,
                _hardwareCcdTopology);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException(L["application_config_incompatible"]);
        }
    }

    private bool HardwareApplicationEnvironmentReady() =>
        _system is
        {
            WindowsSupported: true,
            IsAdministrator: true,
        } &&
        _topology is not null &&
        _smuCoreTopology is not null &&
        _hardwareCpu is not null &&
        _hardwareCcdTopology is not null &&
        WindowsSystemProbe.HasMinimumPhysicalCoreCount(_hardwareCpu.PhysicalCoreCount) &&
        SmuStatus == L["ready"];

    private void EnsureHardwareApplicationReady()
    {
        if (!HardwareApplicationEnvironmentReady())
            throw new InvalidOperationException(L["hardware_requirements"]);
    }

    private RyzenSmuCliBackend CreateApplicationBackend(bool hardwareWritesEnabled)
    {
        if (_smuCoreTopology is null)
            throw new InvalidOperationException(L["hardware_requirements"]);
        return new RyzenSmuCliBackend(
            _settings.SmuBackend == SmuBackendKind.Arca ? ArcaSmuPath : LegacySmuPath,
            _smuCoreTopology,
            hardwareWritesEnabled,
            _settings.SmuBackend == SmuBackendKind.Legacy,
            dotnetRoot: _dotnetRoot);
    }

    private async Task WriteApplicationAuditAsync(
        string action,
        bool success,
        AppliedConfiguration? configuration,
        IReadOnlyDictionary<int, int>? previousOffsets,
        IReadOnlyDictionary<int, int>? targetOffsets,
        int? previousFmax,
        int? targetFmax,
        Exception? exception)
    {
        try
        {
            await _applicationAuditWriter.WriteAsync(
                action,
                success,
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
                },
                CancellationToken.None);
        }
        catch (Exception auditError) when (
            auditError is IOException or UnauthorizedAccessException)
        {
            // A logging failure must not turn a verified hardware operation into a failure.
        }
    }

    private bool HardwareEnvironmentReady(bool requireComponents) =>
        _system is
        {
            WindowsSupported: true,
            IsAdministrator: true,
        } &&
        _topology is not null &&
        _smuCoreTopology is not null &&
        _hardwareCpu is not null &&
        WindowsSystemProbe.HasMinimumPhysicalCoreCount(_hardwareCpu.PhysicalCoreCount) &&
        (!requireComponents ||
         SmuStatus == L["ready"] &&
         _voltageSourceReady &&
         VoltageSourceComponentExists(_settings) &&
         (!UseInternalWorkload ||
          File.Exists(WorkloadHelperPath) && Avx2.IsSupported));

    private async Task ValidateCurrentHardwareEnvironmentAsync(
        bool requireSelectedSensor)
    {
        if (!HardwareEnvironmentReady(requireComponents: true) ||
            _topology is null ||
            _smuCoreTopology is null)
        {
            var failure = DescribeHardwareReadinessFailure();
            await LogLocalFailureAsync(
                "preflight",
                failure.Subsystem,
                failure.Code,
                blocking: true);
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        if (_hardwareCcdTopology is null)
        {
            await LogLocalFailureAsync(
                "preflight",
                "topology",
                "ccd_topology_unavailable",
                blocking: true,
                detail: _hardwareInfoError);
            throw new InvalidOperationException(L["ccd_topology_unavailable"]);
        }
        var backend = new RyzenSmuCliBackend(
            _settings.SmuBackend == SmuBackendKind.Arca ? ArcaSmuPath : LegacySmuPath,
            _smuCoreTopology,
            false,
            _settings.SmuBackend == SmuBackendKind.Legacy,
            dotnetRoot: _dotnetRoot);
        try
        {
            await backend.ValidateTopologyAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            await LogLocalFailureAsync(
                "preflight",
                "smu",
                "smu_topology_revalidation_failed",
                blocking: true,
                exception);
            throw;
        }
        if (!requireSelectedSensor)
            return;
        if (SelectedSensor is null)
        {
            await LogLocalFailureAsync(
                "preflight",
                "voltage",
                "voltage_sensor_not_selected",
                blocking: true);
            throw new SensorException(L["select_sensor"]);
        }
        IReadOnlyList<VoltageSensor> sensors;
        try
        {
            sensors = await EnumerateVoltageSensorsAsync(
                _settings,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            await LogLocalFailureAsync(
                "preflight",
                "voltage",
                "voltage_source_revalidation_failed",
                blocking: true,
                exception);
            throw;
        }
        if (!sensors.Any(sensor =>
                sensor.SensorId == SelectedSensor.SensorId &&
                sensor.HardwareId == SelectedSensor.HardwareId &&
                sensor.SensorName == SelectedSensor.SensorName &&
                sensor.CurrentValueV is > 0 &&
                double.IsFinite(sensor.CurrentValueV.Value)))
        {
            await LogLocalFailureAsync(
                "preflight",
                "voltage",
                "selected_voltage_sensor_unavailable",
                blocking: true);
            throw new SensorException(L["select_sensor"]);
        }
    }

    private (string Subsystem, string Code) DescribeHardwareReadinessFailure()
    {
        if (_system?.WindowsSupported != true)
            return ("platform", "windows_version_or_architecture_unsupported");
        if (!_system.IsAdministrator)
            return ("privilege", "administrator_rights_missing");
        if (_hardwareCpu is null)
            return ("platform", "amd_ryzen_processor_required");
        if (_topology is null ||
            _smuCoreTopology is null ||
            !WindowsSystemProbe.HasMinimumPhysicalCoreCount(
                _hardwareCpu.PhysicalCoreCount))
        {
            return ("topology", "processor_topology_unusable");
        }
        if (SmuStatus != L["ready"])
            return ("smu", "smu_not_ready");
        if (!_voltageSourceReady ||
            !VoltageSourceComponentExists(_settings))
        {
            return ("voltage", "voltage_source_not_ready");
        }
        if (UseInternalWorkload &&
            (!File.Exists(WorkloadHelperPath) || !Avx2.IsSupported))
        {
            return ("workload", "internal_workload_unavailable");
        }
        return ("preflight", "hardware_requirements_not_met");
    }

    private void RaiseCommandStates()
    {
        DetectCommand.RaiseCanExecuteChanged();
        RefreshSensorsCommand.RaiseCanExecuteChanged();
        ValidateRankingCommand.RaiseCanExecuteChanged();
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        SmokeTestCommand.RaiseCanExecuteChanged();
        OpenResultApplicationCommand.RaiseCanExecuteChanged();
        OpenResultsCommand.RaiseCanExecuteChanged();
        OpenLogsCommand.RaiseCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        _sessionCancellation?.Cancel();
        _stopwatchTimer?.Dispose();
        await DrainTuningCheckupSessionAsync();
        await _hardwareActivityOwner.DisposeAsync();
        if (_logger is not null)
            await _logger.DisposeAsync();
        await _tuningCheckupReportStore.DisposeAsync();
    }
}
