// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.App.Startup;

namespace CurveAlign.App.Presentation;

public sealed record ResultCandidateOption(
    ResultApplicationCandidate Candidate,
    string DisplayName);

internal enum LoadToggleDecision
{
    None,
    Start,
    Stop,
}

internal enum ResultApplicationScreenshotTopology
{
    SingleCcd9800X3D,
    DualCcd9950X,
}

internal enum ResultApplicationScreenshotState
{
    Idle,
    LightRunning,
    HeavyWarming,
    HeavySteady,
    HeavyStopped,
    HeavyError,
    HeavyVerifiedReset,
}

internal readonly record struct ResultApplicationScreenshotFixture(
    ResultApplicationScreenshotTopology Topology,
    ResultApplicationScreenshotState State)
{
    internal static ResultApplicationScreenshotFixture Default =>
        new(
            ResultApplicationScreenshotTopology.DualCcd9950X,
            ResultApplicationScreenshotState.HeavySteady);
}

public sealed class ApplicationCoreRow : ObservableObject
{
    private int _offset;

    public required int CoreId { get; init; }
    public required int CcdId { get; init; }
    public required string Label { get; init; }
    public required string DecreaseAutomationName { get; init; }
    public required string IncreaseAutomationName { get; init; }
    public int Offset
    {
        get => _offset;
        set => SetProperty(ref _offset, value);
    }
}

public sealed class ResultApplicationViewModel : ObservableObject, IAsyncDisposable
{
    private readonly MainViewModel _host;
    private readonly SynchronizationContext _uiContext;
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private ResultCandidateOption? _selectedCandidate;
    private AppliedConfiguration? _loadedConfiguration;
    private LightLoadMonitorSession? _loadSession;
    private Action<VoltageSample>? _loadVoltageHandler;
    private Task? _loadObservation;
    private VoltageSample? _latestLoadVoltage;
    private HeavyLoadMonitorSession? _heavyLoadSession;
    private Task? _heavyLoadObservation;
    private readonly CancellationTokenSource _heavyLoadLifetime = new();
    private readonly HeavyLoadElapsedState _heavyElapsedState = new();
    private CancellationTokenSource? _heavyTimerSource;
    private Task? _heavyTimerTask;
    private HeavyWorkloadPhase _heavyLoadPhase = HeavyWorkloadPhase.Stopped;
    private Action<HeavyWorkloadTelemetrySample>? _heavyTelemetryHandler;
    private Action<HeavyWorkloadPhase>? _heavyPhaseHandler;
    private Dictionary<int, int> _editorBaseOffsets =
        new Dictionary<int, int>();
    private int? _editorBaseFmaxMhz;
    private string _editorBaseSummary = "—";
    private int _fmaxMhz;
    private bool _applyAtStartup;
    private bool _applyFmaxAtStartup;
    private bool _isWorking;
    private bool _isLoadRunning;
    private bool _isLoadTransitioning;
    private bool _isHeavyLoadRunning;
    private bool _isHeavyLoadTransitioning;
    private bool _hasHeavyLoadTelemetry;
    private bool _externalOperationBusy;
    private bool _disposed;
    private string _liveVoltageText = "—";
    private string _heavyElapsedText = "00:00:00";
    private string _heavyVcoreText = "—";
    private string _heavyTemperatureText = "—";
    private string _sourceSummary = "—";
    private string _startupTaskStatusText = "—";
    private string _statusText = "—";

    public ResultApplicationViewModel(MainViewModel host)
    {
        _host = host;
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();
        L = host.L;
        _fmaxMhz = host.ApplicationDefaultFmaxMhz;
        _applyAtStartup = host.ApplySavedConfigurationAtStartup;
        _applyFmaxAtStartup = host.ApplyFmaxAtStartup;
        ApplyCommand = new AsyncCommand(
            ApplyAsync,
            () => CanApplyOffsets,
            host.HandleResultApplicationError);
        ReadHardwareCommand = new AsyncCommand(
            ReadHardwareAsync,
            () => CanReadHardware,
            host.HandleResultApplicationError);
        SaveCommand = new AsyncCommand(
            SaveAsync,
            () => CanSaveConfiguration,
            host.HandleResultApplicationError);
        LoadCommand = new AsyncCommand(
            LoadAsync,
            () => ProductionActionsAllowed && !IsWorking,
            host.HandleResultApplicationError);
        DeleteLocalCommand = new AsyncCommand(
            DeleteSelectedLocalConfigurationAsync,
            () => CanDeleteLocalConfiguration,
            host.HandleResultApplicationError);
        ApplyFmaxCommand = new AsyncCommand(
            ApplyFmaxAsync,
            () => CanApplyFmax,
            host.HandleResultApplicationError);
        ToggleLoadCommand = new AsyncCommand(
            ToggleLoadAsync,
            () => ProductionActionsAllowed &&
                  !IsWorking &&
                  !IsLoadTransitioning
                  && !IsHeavyLoadRunning &&
                  !IsHeavyLoadTransitioning
                  && !ExternalOperationBusy
                  ,
            host.HandleResultApplicationError);
        ToggleHeavyLoadCommand = new AsyncCommand(
            ToggleHeavyLoadAsync,
            () => ProductionActionsAllowed &&
                  !IsWorking &&
                  !IsLoadRunning &&
                  !IsLoadTransitioning &&
                  !IsHeavyLoadTransitioning
                  && !ExternalOperationBusy
                  ,
            host.HandleResultApplicationError);
        ToggleStartupCommand = new AsyncCommand(
            UpdateStartupTaskAsync,
            () => ProductionActionsAllowed && !IsWorking,
            host.HandleResultApplicationError);
    }

    public Localizer L { get; }
    public ObservableCollection<ResultCandidateOption> Candidates { get; } = [];
    public ObservableCollection<ApplicationCoreRow> Ccd0Rows { get; } = [];
    public ObservableCollection<ApplicationCoreRow> Ccd1Rows { get; } = [];
    public AsyncCommand ApplyCommand { get; }
    public AsyncCommand ReadHardwareCommand { get; }
    public AsyncCommand SaveCommand { get; }
    public AsyncCommand LoadCommand { get; }
    public AsyncCommand DeleteLocalCommand { get; }
    public AsyncCommand ApplyFmaxCommand { get; }
    public AsyncCommand ToggleLoadCommand { get; }
    public AsyncCommand ToggleHeavyLoadCommand { get; }
    public AsyncCommand ToggleStartupCommand { get; }
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "WPF binds this value through the view-model instance.")]
    public string OffsetRangeText =>
        $"{ProductLimits.MinimumApplicableCoOffset} … " +
        $"{ProductLimits.MaximumApplicableCoOffset}";
    public bool HasCcd1 => Ccd1Rows.Count != 0;
    public bool FmaxAvailable => _host.ApplicationFmaxAvailable;
    private bool ProductionActionsAllowed => _host.ProductionActionsAllowed;
    public bool CanEdit => !IsWorking && Ccd0Rows.Count != 0;
    public bool CanApplyOffsets =>
        ProductionActionsAllowed && CanEdit && !IsLoadRunning && !IsLoadTransitioning
        && !IsHeavyLoadRunning && !IsHeavyLoadTransitioning
        ;
    public bool IsConfigurationModified
    {
        get
        {
            var rows = Ccd0Rows.Concat(Ccd1Rows).ToArray();
            return rows.Length != _editorBaseOffsets.Count ||
                   rows.Any(row =>
                       !_editorBaseOffsets.TryGetValue(
                           row.CoreId,
                           out var original) ||
                       original != row.Offset) ||
                   (FmaxAvailable ? FmaxMhz : null) != _editorBaseFmaxMhz;
        }
    }
    public bool CanModifyConfiguration => CanEdit;
    public bool CanReadHardware =>
        ProductionActionsAllowed && !IsWorking && !IsLoadRunning && !IsLoadTransitioning
        && !IsHeavyLoadRunning && !IsHeavyLoadTransitioning
        ;
    public bool CanDeleteLocalConfiguration =>
        ProductionActionsAllowed &&
        !IsWorking &&
        SelectedCandidate?.Candidate.LocalConfigurationId is not null;
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "The editor binds to a separate property for FMax availability.")]
    public bool CanSaveConfiguration =>
        ProductionActionsAllowed && CanEdit;
    public bool CanEditFmax => !IsWorking && FmaxAvailable;
    public bool CanApplyFmax =>
        ProductionActionsAllowed && CanEditFmax && !IsLoadRunning && !IsLoadTransitioning
        && !IsHeavyLoadRunning && !IsHeavyLoadTransitioning
        ;
    public bool HasActiveLoadSession =>
        _loadSession is not null
        || _heavyLoadSession is not null
        ;
    public bool IsLoadRunning
    {
        get => _isLoadRunning;
        private set
        {
            if (!SetProperty(ref _isLoadRunning, value))
                return;
            RaisePropertyChanged(nameof(IsLoadVoltageVisible));
            RaisePropertyChanged(nameof(LoadButtonText));
            RaisePropertyChanged(nameof(CanApplyOffsets));
            RaisePropertyChanged(nameof(CanApplyFmax));
            RaisePropertyChanged(nameof(CanReadHardware));
            ApplyCommand.RaiseCanExecuteChanged();
            ApplyFmaxCommand.RaiseCanExecuteChanged();
            ReadHardwareCommand.RaiseCanExecuteChanged();
            ToggleHeavyLoadCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsLoadTransitioning
    {
        get => _isLoadTransitioning;
        private set
        {
            if (!SetProperty(ref _isLoadTransitioning, value))
                return;
            RaisePropertyChanged(nameof(LoadButtonText));
            ToggleLoadCommand.RaiseCanExecuteChanged();
            ToggleHeavyLoadCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsLoadVoltageVisible => IsLoadRunning;
    public string LoadButtonText => L[
        IsLoadRunning
            ? "application_stop_load"
            : IsLoadTransitioning
                ? "application_load_transitioning"
                : "application_start_load"];
    public string LiveSensorText => _host.ApplicationSelectedSensorName;
    public string LiveVoltageText
    {
        get => _liveVoltageText;
        private set => SetProperty(ref _liveVoltageText, value);
    }
    internal bool ExternalOperationBusy
    {
        get => _externalOperationBusy;
        set
        {
            if (!SetProperty(ref _externalOperationBusy, value))
                return;
            ToggleLoadCommand.RaiseCanExecuteChanged();
            ToggleHeavyLoadCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsHeavyLoadRunning
    {
        get => _isHeavyLoadRunning;
        private set
        {
            if (!SetProperty(ref _isHeavyLoadRunning, value))
                return;
            RaisePropertyChanged(nameof(HeavyLoadButtonText));
            RaisePropertyChanged(nameof(CanApplyOffsets));
            RaisePropertyChanged(nameof(CanApplyFmax));
            RaisePropertyChanged(nameof(CanReadHardware));
            ApplyCommand.RaiseCanExecuteChanged();
            ApplyFmaxCommand.RaiseCanExecuteChanged();
            ReadHardwareCommand.RaiseCanExecuteChanged();
            RaisePropertyChanged(nameof(IsHeavyTelemetryVisible));
            ToggleLoadCommand.RaiseCanExecuteChanged();
        }
    }
    public bool IsHeavyLoadTransitioning
    {
        get => _isHeavyLoadTransitioning;
        private set
        {
            if (!SetProperty(ref _isHeavyLoadTransitioning, value))
                return;
            RaisePropertyChanged(nameof(HeavyLoadButtonText));
            ToggleLoadCommand.RaiseCanExecuteChanged();
            ToggleHeavyLoadCommand.RaiseCanExecuteChanged();
        }
    }
    public string HeavyLoadButtonText => L[
        IsHeavyLoadRunning
            ? "application_stop_heavy_load"
            : IsHeavyLoadTransitioning
                ? "application_load_transitioning"
                : "application_start_heavy_load"];
    public bool IsHeavyTelemetryVisible =>
        IsHeavyLoadRunning || _hasHeavyLoadTelemetry;
    public string HeavyElapsedText
    {
        get => _heavyElapsedText;
        private set => SetProperty(ref _heavyElapsedText, value);
    }
    public string HeavyVcoreText
    {
        get => _heavyVcoreText;
        private set => SetProperty(ref _heavyVcoreText, value);
    }
    public string HeavyTemperatureText
    {
        get => _heavyTemperatureText;
        private set => SetProperty(ref _heavyTemperatureText, value);
    }
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "WPF binds this value through the view-model instance.")]
    public string HeavyTemperatureSourceText => "Tctl/Tdie";
    public string HeavyLoadPhaseText => L[
        _heavyLoadPhase switch
        {
            HeavyWorkloadPhase.Starting => "application_heavy_phase_starting",
            HeavyWorkloadPhase.WarmingUp => "application_heavy_phase_warming",
            HeavyWorkloadPhase.Steady => "application_heavy_phase_steady",
            _ => "application_heavy_phase_stopped",
        }];
    public string StartupTaskStatusText
    {
        get => _startupTaskStatusText;
        private set => SetProperty(ref _startupTaskStatusText, value);
    }
    public string SourceSummary
    {
        get => _sourceSummary;
        private set => SetProperty(ref _sourceSummary, value);
    }
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }
    public bool IsWorking
    {
        get => _isWorking;
        private set
        {
            if (!SetProperty(ref _isWorking, value))
                return;
            RaisePropertyChanged(nameof(CanEdit));
            RaisePropertyChanged(nameof(CanApplyOffsets));
            RaisePropertyChanged(nameof(CanModifyConfiguration));
            RaisePropertyChanged(nameof(CanReadHardware));
            RaisePropertyChanged(nameof(CanDeleteLocalConfiguration));
            RaisePropertyChanged(nameof(CanSaveConfiguration));
            RaisePropertyChanged(nameof(CanEditFmax));
            RaisePropertyChanged(nameof(CanApplyFmax));
            RaiseCommandStates();
        }
    }
    public ResultCandidateOption? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (!SetProperty(ref _selectedCandidate, value))
                return;
            _loadedConfiguration = null;
            RaisePropertyChanged(nameof(CanDeleteLocalConfiguration));
            DeleteLocalCommand.RaiseCanExecuteChanged();
            if (value is null)
                return;
            Populate(
                value.Candidate.Offsets,
                value.Candidate.FmaxMhz,
                value.DisplayName);
            RaisePropertyChanged(nameof(CanApplyFmax));
        }
    }
    public int FmaxMhz
    {
        get => _fmaxMhz;
        set
        {
            if (SetProperty(ref _fmaxMhz, value))
                UpdateEditorState();
        }
    }
    public bool ApplyAtStartup
    {
        get => _applyAtStartup;
        set
        {
            if (!SetProperty(ref _applyAtStartup, value))
                return;
            if (!value)
                ApplyFmaxAtStartup = false;
        }
    }
    public bool ApplyFmaxAtStartup
    {
        get => _applyFmaxAtStartup;
        set => SetProperty(ref _applyFmaxAtStartup, value);
    }

    public async Task InitializeAsync()
    {
        if (!ProductionActionsAllowed)
            return;
        IsWorking = true;
        try
        {
            await RefreshStartupTaskStatusAsync();
            var candidates = await _host.LoadCompatibleResultCandidatesAsync(
                CancellationToken.None);
            ReplaceLocalCandidates(candidates);
            if (Candidates.Count != 0)
            {
                StatusText = L.Format("application_results_found", Candidates.Count);
            }
            else
            {
                SourceSummary = L["application_no_results"];
                StatusText = L["application_no_results_hint"];
            }
        }
        finally
        {
            IsWorking = false;
            RaisePropertyChanged(nameof(CanEdit));
            RaisePropertyChanged(nameof(CanApplyOffsets));
            RaiseCommandStates();
        }
    }

    internal void PrepareForScreenshot() =>
        PrepareForScreenshot(ResultApplicationScreenshotFixture.Default);

    internal void PrepareForScreenshot(
        ResultApplicationScreenshotFixture fixture)
    {
        if (!_host.IsScreenshotMode)
        {
            throw new InvalidOperationException(
                "Preview state is available only in screenshot mode.");
        }
        ValidateScreenshotFixture(fixture);
        var coreCount = fixture.Topology ==
            ResultApplicationScreenshotTopology.SingleCcd9800X3D
                ? 8
                : 16;
        var ccdCount = coreCount == 8 ? 1 : 2;
        var fmaxMhz = coreCount == 8 ? 5225 : 5250;
        var cpuModel = coreCount == 8
            ? "AMD Ryzen 7 9800X3D 8-Core Processor"
            : "AMD Ryzen 9 9950X 16-Core Processor";
        var offsets = Enumerable.Range(0, coreCount).ToDictionary(
            core => core,
            core => core % 8 == 0 ? 0 : -Math.Min(7 + (core % 8 - 1) * 4, 40));
        var candidate = new ResultApplicationCandidate
        {
            Id = "screenshot",
            CompletedAtUtc = new DateTimeOffset(2026, 7, 29, 5, 30, 0, TimeSpan.Zero),
            SourceKind = "target_profile",
            SourceReportPath = @"reports\session-20260729-153000\result.json",
            CpuManufacturer = "AuthenticAMD",
            CpuModel = cpuModel,
            PhysicalCoreCount = coreCount,
            LogicalProcessorCount = coreCount * 2,
            CcdCount = ccdCount,
            CoreToCcd = Enumerable.Range(0, coreCount).ToDictionary(
                core => core,
                core => core / 8),
            Offsets = offsets,
            TargetVoltagesByCcd = Enumerable.Range(0, ccdCount)
                .ToDictionary(ccd => ccd, _ => 1.18),
            FmaxMhz = fmaxMhz,
        };
        Candidates.Clear();
        var option = new ResultCandidateOption(candidate, CandidateDisplayName(candidate));
        Candidates.Add(option);
        SelectedCandidate = option;
        ApplyAtStartup = true;
        ApplyFmaxAtStartup = true;
        StartupTaskStatusText = L["application_startup_task_ready"];
        StatusText = L["application_config_loaded"];
        PrepareLoadStateForScreenshot(fixture.State);
    }

    private static void ValidateScreenshotFixture(
        ResultApplicationScreenshotFixture fixture)
    {
        if (!Enum.IsDefined(fixture.Topology))
            throw new ArgumentOutOfRangeException(nameof(fixture));
        if (!Enum.IsDefined(fixture.State))
            throw new ArgumentOutOfRangeException(nameof(fixture));
    }

    private void PrepareLoadStateForScreenshot(
        ResultApplicationScreenshotState state)
    {
        IsLoadTransitioning = false;
        IsLoadRunning = false;
        LiveVoltageText = "—";
        IsHeavyLoadTransitioning = false;
        IsHeavyLoadRunning = false;
        _heavyLoadPhase = HeavyWorkloadPhase.Stopped;
        _hasHeavyLoadTelemetry = false;
        HeavyElapsedText = "00:00:00";
        HeavyVcoreText = "—";
        HeavyTemperatureText = "—";

        switch (state)
        {
            case ResultApplicationScreenshotState.Idle:
                break;
            case ResultApplicationScreenshotState.LightRunning:
                IsLoadRunning = true;
                LiveVoltageText = "1.0960 V";
                StatusText = L["application_load_started"];
                break;
            case ResultApplicationScreenshotState.HeavyWarming:
                PrepareHeavyLoadScreenshotState(
                    HeavyWorkloadPhase.WarmingUp,
                    running: true,
                    "00:00:00",
                    "1.0750 V",
                    "63.8 °C");
                StatusText = L["application_heavy_load_warming"];
                break;
            case ResultApplicationScreenshotState.HeavySteady:
                PrepareHeavyLoadScreenshotState(
                    HeavyWorkloadPhase.Steady,
                    running: true,
                    "00:18:42",
                    "1.1840 V",
                    "74.6 °C");
                StatusText = L["application_heavy_load_started"];
                break;
            case ResultApplicationScreenshotState.HeavyStopped:
                PrepareHeavyLoadScreenshotState(
                    HeavyWorkloadPhase.Stopped,
                    running: false,
                    "00:03:27",
                    "1.0750 V",
                    "95.4 °C");
                StatusText = L["application_heavy_load_stopped"];
                break;
            case ResultApplicationScreenshotState.HeavyError:
                PrepareHeavyLoadScreenshotState(
                    HeavyWorkloadPhase.Stopped,
                    running: false,
                    "00:01:14",
                    "1.1025 V",
                    "82.1 °C");
                StatusText = L["application_heavy_load_failed"];
                break;
            case ResultApplicationScreenshotState.HeavyVerifiedReset:
                PrepareHeavyLoadScreenshotState(
                    HeavyWorkloadPhase.Steady,
                    running: true,
                    "00:00:00",
                    "1.1688 V",
                    "76.2 °C");
                StatusText = L["application_heavy_load_started"];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(state));
        }

        RaisePropertyChanged(nameof(IsHeavyTelemetryVisible));
        RaisePropertyChanged(nameof(HeavyLoadPhaseText));
        RaiseCommandStates();
    }

    private void PrepareHeavyLoadScreenshotState(
        HeavyWorkloadPhase phase,
        bool running,
        string elapsed,
        string vcore,
        string temperature)
    {
        _heavyLoadPhase = phase;
        _hasHeavyLoadTelemetry = true;
        IsHeavyLoadRunning = running;
        HeavyElapsedText = elapsed;
        HeavyVcoreText = vcore;
        HeavyTemperatureText = temperature;
    }

    public void AdjustCore(ApplicationCoreRow row, int delta)
    {
        if (!CanModifyConfiguration)
            return;
        row.Offset = Math.Clamp(
            row.Offset + delta,
            ProductLimits.MinimumCoOffset,
            ProductLimits.MaximumCoOffset);
    }

    public void AdjustCcd(int ccdId, int delta)
    {
        if (!CanModifyConfiguration)
            return;
        foreach (var row in ccdId == 0 ? Ccd0Rows : Ccd1Rows)
            AdjustCore(row, delta);
    }

    public void AdjustFmax(int direction)
    {
        if (!CanEditFmax)
            return;
        if (direction is not (-1 or 1))
            throw new ArgumentOutOfRangeException(nameof(direction));
        const int step = ProductLimits.FmaxStepMhz;
        var current = Math.Clamp(
            (long)FmaxMhz,
            step,
            ProductLimits.MaximumFmaxMhz);
        var adjusted = direction > 0
            ? current % step == 0
                ? current + step
                : ((current + step - 1) / step) * step
            : current % step == 0
                ? current - step
                : (current / step) * step;
        FmaxMhz = (int)Math.Clamp(
            adjusted,
            step,
            ProductLimits.MaximumFmaxMhz);
    }

    private async Task ApplyAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            var configuration = CurrentConfiguration(includeFmax: false);
            if (await _host.ApplyHardwareOffsetsAsync(
                    configuration,
                    CancellationToken.None,
                    ResetHeavyElapsedAfterVerifiedApply))
            {
                StatusText = L["application_apply_complete"];
            }
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task ApplyFmaxAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            if (await _host.ApplyHardwareFmaxAsync(
                    FmaxMhz,
                    CancellationToken.None,
                    ResetHeavyElapsedAfterVerifiedApply))
            {
                StatusText = L["application_fmax_complete"];
            }
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task ToggleLoadAsync()
    {
        _host.EnsureProductionActionsAllowed();
        var stopRequested = IsLoadRunning || _loadSession is not null;
        await _loadGate.WaitAsync();
        try
        {
            var decision = ResolveLoadToggleDecision(
                stopRequested,
                _loadSession is not null);
            if (decision == LoadToggleDecision.None)
                return;
            if (decision == LoadToggleDecision.Stop)
            {
                await StopLoadCoreAsync(showStoppedStatus: true);
                return;
            }
            if (_heavyLoadSession is not null || IsHeavyLoadTransitioning)
            {
                throw new InvalidOperationException(
                    L["application_load_mode_conflict"]);
            }
            await StartLoadAsync();
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task StartLoadAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsLoadTransitioning = true;
        try
        {
            var session = await _host.StartApplicationLightLoadAsync(
                CancellationToken.None);
            if (session is null)
                return;
            _loadSession = session;
            _loadVoltageHandler = sample =>
                LoadVoltageUpdated(session, sample);
            session.VoltageUpdated += _loadVoltageHandler;
            _latestLoadVoltage = null;
            IsLoadRunning = true;
            LiveVoltageText = "—";
            RaisePropertyChanged(nameof(LiveSensorText));
            StatusText = L["application_load_started"];
            _loadObservation = ObserveLoadAsync(session);
        }
        finally
        {
            IsLoadTransitioning = false;
        }
    }

    private async Task StopLoadCoreAsync(bool showStoppedStatus)
    {
        var session = _loadSession;
        if (session is null)
            return;
        Exception? stopError = null;
        IsLoadTransitioning = true;
        try
        {
            await session.StopAsync();
            if (showStoppedStatus)
                StatusText = L["application_load_stopped"];
        }
        catch (Exception exception)
        {
            stopError = exception;
        }
        finally
        {
            UnsubscribeLoadSession(session);
            _loadSession = null;
            _latestLoadVoltage = null;
            IsLoadRunning = false;
            LiveVoltageText = "—";
            try
            {
                await _host.EndOwnedHardwareActivityAsync(session);
            }
            catch (Exception exception)
            {
                stopError ??= exception;
            }
            IsLoadTransitioning = false;
        }
        if (stopError is not null)
            throw stopError;
    }

    private async Task ObserveLoadAsync(LightLoadMonitorSession session)
    {
        Exception? failure = null;
        try
        {
            await session.Completion;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        await _loadGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_loadSession, session))
                return;
            UnsubscribeLoadSession(session);
            _loadSession = null;
            _latestLoadVoltage = null;
            IsLoadRunning = false;
            LiveVoltageText = "—";
            StatusText = failure is null
                ? L["application_load_stopped"]
                : L["application_load_failed"];
            try
            {
                await _host.EndOwnedHardwareActivityAsync(session);
            }
            catch
            {
                // Completion state has already been reflected in the UI.
            }
        }
        finally
        {
            _loadGate.Release();
        }
        if (failure is not null)
            _host.HandleResultApplicationError(failure);
    }

    private void LoadVoltageUpdated(
        LightLoadMonitorSession session,
        VoltageSample sample)
    {
        _uiContext.Post(_ =>
        {
            if (ReferenceEquals(_loadSession, session) && IsLoadRunning)
            {
                _latestLoadVoltage = sample;
                LiveVoltageText = $"{sample.VoltageV:F4} V";
            }
        }, null);
    }

    private void UnsubscribeLoadSession(LightLoadMonitorSession session)
    {
        if (_loadVoltageHandler is not null)
            session.VoltageUpdated -= _loadVoltageHandler;
        _loadVoltageHandler = null;
    }

    internal static LoadToggleDecision ResolveLoadToggleDecision(
        bool stopRequested,
        bool sessionExists) =>
        stopRequested
            ? sessionExists
                ? LoadToggleDecision.Stop
                : LoadToggleDecision.None
            : sessionExists
                ? LoadToggleDecision.None
                : LoadToggleDecision.Start;

    private async Task ToggleHeavyLoadAsync()
    {
        _host.EnsureProductionActionsAllowed();
        var stopRequested =
            IsHeavyLoadRunning || _heavyLoadSession is not null;
        await _loadGate.WaitAsync();
        try
        {
            var decision = ResolveLoadToggleDecision(
                stopRequested,
                _heavyLoadSession is not null);
            if (decision == LoadToggleDecision.None)
                return;
            if (decision == LoadToggleDecision.Stop)
            {
                await StopHeavyLoadCoreAsync(showStoppedStatus: true);
                return;
            }
            if (_loadSession is not null || IsLoadTransitioning)
            {
                throw new InvalidOperationException(
                    L["application_load_mode_conflict"]);
            }
            if (_heavyLoadSession is null)
                await StartHeavyLoadAsync();
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task StartHeavyLoadAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsHeavyLoadTransitioning = true;
        try
        {
            var session = await _host.StartApplicationHeavyLoadAsync(
                _heavyLoadLifetime.Token);
            if (session is null)
                return;

            ResetHeavyDisplayForStart();
            _heavyTelemetryHandler = sample =>
                HeavyTelemetryUpdated(session, sample);
            _heavyPhaseHandler = phase =>
                HeavyLoadPhaseChanged(session, phase);
            session.TelemetryUpdated += _heavyTelemetryHandler;
            session.PhaseChanged += _heavyPhaseHandler;
            _heavyLoadSession = session;
            IsHeavyLoadRunning = true;
            ApplyHeavyLoadPhase(session, session.CurrentPhase);
            _heavyLoadObservation = ObserveHeavyLoadAsync(session);
        }
        finally
        {
            IsHeavyLoadTransitioning = false;
        }
    }

    private async Task StopHeavyLoadCoreAsync(bool showStoppedStatus)
    {
        var session = _heavyLoadSession;
        if (session is null)
            return;

        Exception? stopError = null;
        IsHeavyLoadTransitioning = true;
        try
        {
            await session.StopAsync();
            if (showStoppedStatus)
                StatusText = L["application_heavy_load_stopped"];
        }
        catch (Exception exception)
        {
            stopError = exception;
        }
        finally
        {
            await StopHeavyTimerAsync();
            UnsubscribeHeavySession(session);
            _heavyLoadSession = null;
            _heavyLoadPhase = HeavyWorkloadPhase.Stopped;
            IsHeavyLoadRunning = false;
            RaisePropertyChanged(nameof(HeavyLoadPhaseText));
            try
            {
                await _host.EndOwnedHardwareActivityAsync(session);
            }
            catch (Exception exception)
            {
                stopError ??= exception;
            }
            IsHeavyLoadTransitioning = false;
        }
        if (stopError is not null)
            throw stopError;
    }

    private async Task ObserveHeavyLoadAsync(HeavyLoadMonitorSession session)
    {
        Exception? failure = null;
        try
        {
            await session.Completion;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        await _loadGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_heavyLoadSession, session))
                return;
            await StopHeavyTimerAsync();
            UnsubscribeHeavySession(session);
            _heavyLoadSession = null;
            _heavyLoadPhase = HeavyWorkloadPhase.Stopped;
            IsHeavyLoadRunning = false;
            IsHeavyLoadTransitioning = false;
            RaisePropertyChanged(nameof(HeavyLoadPhaseText));
            StatusText = failure is null
                ? L["application_heavy_load_stopped"]
                : L["application_heavy_load_failed"];
            try
            {
                await _host.EndOwnedHardwareActivityAsync(session);
            }
            catch
            {
                // Completion state has already been reflected in the UI.
            }
        }
        finally
        {
            _loadGate.Release();
        }
        if (failure is not null)
            _host.HandleResultApplicationError(failure);
    }

    private void HeavyTelemetryUpdated(
        HeavyLoadMonitorSession session,
        HeavyWorkloadTelemetrySample sample)
    {
        _uiContext.Post(_ =>
        {
            if (!ReferenceEquals(_heavyLoadSession, session) ||
                !IsHeavyLoadRunning)
            {
                return;
            }
            _hasHeavyLoadTelemetry = true;
            RaisePropertyChanged(nameof(IsHeavyTelemetryVisible));
            HeavyVcoreText = $"{sample.VcoreVolts:F4} V";
            HeavyTemperatureText =
                $"{sample.CpuTemperatureCelsius:F1} °C";
        }, null);
    }

    private void HeavyLoadPhaseChanged(
        HeavyLoadMonitorSession session,
        HeavyWorkloadPhase phase)
    {
        _uiContext.Post(_ =>
        {
            ApplyHeavyLoadPhase(session, phase);
        }, null);
    }

    private void ApplyHeavyLoadPhase(
        HeavyLoadMonitorSession session,
        HeavyWorkloadPhase phase)
    {
        if (!ReferenceEquals(_heavyLoadSession, session) ||
            !IsHeavyLoadRunning)
        {
            return;
        }
        _heavyLoadPhase = phase;
        RaisePropertyChanged(nameof(HeavyLoadPhaseText));
        if (phase == HeavyWorkloadPhase.Steady)
        {
            StartHeavyTimer();
            StatusText = L["application_heavy_load_started"];
        }
        else if (phase == HeavyWorkloadPhase.WarmingUp)
        {
            StatusText = L["application_heavy_load_warming"];
        }
    }

    private void StartHeavyTimer()
    {
        if (_heavyElapsedState.IsTiming)
            return;
        _heavyElapsedState.EnterSteady();
        _heavyTimerSource = new CancellationTokenSource();
        var source = _heavyTimerSource;
        _heavyTimerTask = RunHeavyTimerAsync(source);
    }

    private async Task RunHeavyTimerAsync(CancellationTokenSource source)
    {
        try
        {
            while (true)
            {
                await Task.Delay(
                    TimeSpan.FromMilliseconds(250),
                    source.Token);
                _uiContext.Post(_ =>
                {
                    if (ReferenceEquals(_heavyTimerSource, source) &&
                        IsHeavyLoadRunning &&
                        _heavyLoadPhase == HeavyWorkloadPhase.Steady)
                    {
                        UpdateHeavyElapsedDisplay();
                    }
                }, null);
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
        }
    }

    private async Task StopHeavyTimerAsync()
    {
        _heavyElapsedState.Stop();
        HeavyElapsedText = FormatHeavyElapsed(_heavyElapsedState.Elapsed);
        var source = _heavyTimerSource;
        var timer = _heavyTimerTask;
        _heavyTimerSource = null;
        _heavyTimerTask = null;
        if (source is null)
            return;
        source.Cancel();
        if (timer is not null)
            await timer;
        source.Dispose();
    }

    private void UpdateHeavyElapsedDisplay()
    {
        _heavyElapsedState.Update();
        HeavyElapsedText = FormatHeavyElapsed(_heavyElapsedState.Elapsed);
    }

    private void ResetHeavyElapsedAfterVerifiedApply()
    {
        if (!IsHeavyLoadRunning ||
            _heavyLoadPhase != HeavyWorkloadPhase.Steady ||
            !_heavyElapsedState.IsTiming)
        {
            return;
        }
        _heavyElapsedState.VerifiedApplication();
        HeavyElapsedText = "00:00:00";
    }

    internal void NotifyHardwareConfigurationVerified() =>
        ResetHeavyElapsedAfterVerifiedApply();

    private void ResetHeavyDisplayForStart()
    {
        _heavyElapsedState.BeginStart();
        _hasHeavyLoadTelemetry = false;
        HeavyElapsedText = "00:00:00";
        HeavyVcoreText = "—";
        HeavyTemperatureText = "—";
        RaisePropertyChanged(nameof(IsHeavyTelemetryVisible));
    }

    private void UnsubscribeHeavySession(HeavyLoadMonitorSession session)
    {
        if (_heavyTelemetryHandler is not null)
            session.TelemetryUpdated -= _heavyTelemetryHandler;
        if (_heavyPhaseHandler is not null)
            session.PhaseChanged -= _heavyPhaseHandler;
        _heavyTelemetryHandler = null;
        _heavyPhaseHandler = null;
    }

    private static string FormatHeavyElapsed(TimeSpan elapsed)
    {
        var totalHours = Math.Max(0, (long)elapsed.TotalHours);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{totalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}");
    }

    private async Task ReadHardwareAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            var snapshot = await _host.ReadHardwareConfigurationAsync(
                CancellationToken.None);
            _selectedCandidate = null;
            RaisePropertyChanged(nameof(SelectedCandidate));
            _loadedConfiguration = null;
            Populate(snapshot.Offsets, snapshot.FmaxMhz, L["application_current_hardware"]);
            StatusText = L["application_hardware_loaded"];
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task SaveAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            var capture = await CaptureObservedVoltageAsync(
                CurrentConfiguration());
            var configuration = capture.Configuration;
            _loadedConfiguration = await _host.SaveActiveApplicationConfigAsync(
                configuration, CancellationToken.None);
            await LoadAsync();
            SetSavedStatus();
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task UpdateStartupTaskAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            var configuration = ApplyAtStartup
                ? CurrentConfiguration(includeFmax: ApplyFmaxAtStartup) with
                {
                    ApplyFmax = ApplyFmaxAtStartup,
                }
                : null;
            var status = await _host.SetApplicationStartupEnabledAsync(
                ApplyAtStartup,
                ApplyFmaxAtStartup,
                configuration,
                CancellationToken.None);
            ApplyStartupTaskStatus(status);
            StatusText = ApplyAtStartup
                ? L["application_startup_task_ready"]
                : L["application_startup_task_removed"];
        }
        catch
        {
            await RefreshStartupTaskStatusAsync();
            throw;
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task RefreshStartupTaskStatusAsync()
    {
        _host.EnsureProductionActionsAllowed();
        var status = await _host.GetApplicationStartupTaskStatusAsync(
            CancellationToken.None);
        ApplyStartupTaskStatus(status);
    }

    private void ApplyStartupTaskStatus(WindowsStartupTaskStatus status)
    {
        ApplyAtStartup = status.IsOperational && _host.ApplySavedConfigurationAtStartup;
        ApplyFmaxAtStartup =
            ApplyAtStartup && _host.ApplyFmaxAtStartup;
        StartupTaskStatusText = L[
            !status.Exists
                ? "application_startup_task_missing"
                : ApplyAtStartup
                    ? "application_startup_task_ready"
                    : status.Enabled
                        ? "application_startup_task_mismatch"
                        : "application_startup_task_disabled"];
    }

    private async Task LoadAsync()
    {
        _host.EnsureProductionActionsAllowed();
        IsWorking = true;
        try
        {
            var configuration = await _host.LoadActiveApplicationConfigAsync(
                CancellationToken.None);
            if (configuration is null)
                throw new InvalidDataException(L["application_saved_config_missing"]);
            foreach (var existing in Candidates
                         .Where(option =>
                             option.Candidate.LocalConfigurationId ==
                             configuration.LocalConfigurationId)
                         .ToArray())
                Candidates.Remove(existing);
            var candidate = new ResultApplicationCandidate
            {
                Id = $"local:{configuration.LocalConfigurationId:N}:" +
                     configuration.LocalRevision,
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
                ObservedVoltageV = configuration.ObservedVoltageV,
                ObservedVoltageAtUtc = configuration.ObservedVoltageAtUtc,
                ObservedVoltageSensorId = configuration.ObservedVoltageSensorId,
                ObservedVoltageSensorName = configuration.ObservedVoltageSensorName,
                LocalConfigurationId = configuration.LocalConfigurationId,
                LocalRevision = configuration.LocalRevision,
                AlgorithmVersion = configuration.AlgorithmVersion,
                ApplyFmax = configuration.ApplyFmax,
                ConfigurationName = configuration.LocalConfigurationName,
            };
            var option = new ResultCandidateOption(
                candidate,
                CandidateDisplayName(candidate));
            Candidates.Insert(0, option);
            SelectedCandidate = option;
            _loadedConfiguration = configuration;
            StatusText = L["application_config_loaded"];
        }
        finally
        {
            IsWorking = false;
        }
    }

    internal async Task DeleteSelectedLocalConfigurationAsync()
    {
        _host.EnsureProductionActionsAllowed();
        var selected = SelectedCandidate;
        if (selected?.Candidate.LocalConfigurationId is not { } configurationId)
            return;
        var confirmationName = string.IsNullOrWhiteSpace(
            selected.Candidate.ConfigurationName)
            ? selected.Candidate.CompletedAtUtc.ToLocalTime().ToString(
                "g",
                CultureInfo.CurrentCulture)
            : NormalizeLegacyLocalConfigurationName(
                selected.Candidate.ConfigurationName.Trim());

        IsWorking = true;
        try
        {
            if (!await _host.ConfirmLocalApplicationConfigDeletionAsync(
                    confirmationName))
                return;
            await _host.DeleteLocalApplicationConfigAsync(
                configurationId,
                CancellationToken.None);
            var candidates = await _host.LoadCompatibleResultCandidatesAsync(
                CancellationToken.None);
            ReplaceLocalCandidates(candidates);
            StatusText = Candidates.Count == 0
                ? L["application_delete_local_config_empty"]
                : L.Format(
                    "application_delete_local_config_complete",
                    Candidates.Count);
        }
        finally
        {
            IsWorking = false;
        }
    }

    internal async Task ImportResultAsync(string[] paths)
    {
        if (!CanReadHardware)
            return;
        IsWorking = true;
        try
        {
            var item = await _host.ImportResultAsync(paths);
            if (item is null)
                return;
            ReplaceLocalCandidates(await _host.LoadCompatibleResultCandidatesAsync(CancellationToken.None));
            SelectedCandidate = Candidates.Single(c => c.Candidate.LocalConfigurationId == item.LocalConfigurationId);
            StatusText = L["application_config_loaded"];
        }
        finally
        {
            IsWorking = false;
        }
    }

    internal async Task RenameAsync(string name)
    {
        if (!CanDeleteLocalConfiguration || SelectedCandidate?.Candidate.LocalConfigurationId is not Guid id)
            return;
        await _host.RenameLocalApplicationConfigAsync(id, name, CancellationToken.None);
        ReplaceLocalCandidates(await _host.LoadCompatibleResultCandidatesAsync(CancellationToken.None));
        SelectedCandidate = Candidates.Single(c => c.Candidate.LocalConfigurationId == id);
    }

    internal void ReplaceLocalCandidates(
        IReadOnlyList<ResultApplicationCandidate> candidates)
    {
        SelectedCandidate = null;
        Candidates.Clear();
        foreach (var candidate in candidates)
        {
            Candidates.Add(new ResultCandidateOption(
                candidate,
                CandidateDisplayName(candidate)));
        }
        if (Candidates.Count != 0)
        {
            SelectedCandidate = Candidates[0];
            return;
        }
        ClearEditor();
    }

    private void ClearEditor()
    {
        foreach (var row in Ccd0Rows.Concat(Ccd1Rows))
            row.PropertyChanged -= CoreRowPropertyChanged;
        Ccd0Rows.Clear();
        Ccd1Rows.Clear();
        _loadedConfiguration = null;
        _editorBaseOffsets.Clear();
        _editorBaseFmaxMhz = null;
        _editorBaseSummary = L["application_no_results"];
        SourceSummary = L["application_no_results"];
        RaisePropertyChanged(nameof(HasCcd1));
        RaisePropertyChanged(nameof(CanEdit));
        RaisePropertyChanged(nameof(CanApplyOffsets));
        RaisePropertyChanged(nameof(CanModifyConfiguration));
        RaisePropertyChanged(nameof(CanDeleteLocalConfiguration));
        RaisePropertyChanged(nameof(CanSaveConfiguration));
        RaisePropertyChanged(nameof(CanEditFmax));
        RaisePropertyChanged(nameof(CanApplyFmax));
        RaiseCommandStates();
    }

    private AppliedConfiguration CurrentConfiguration(bool includeFmax = true)
    {
        var offsets = Ccd0Rows
            .Concat(Ccd1Rows)
            .OrderBy(row => row.CoreId)
            .ToDictionary(row => row.CoreId, row => row.Offset);
        HardwareSafety.ValidateAppliedOffsets(offsets);
        var source = SelectedCandidate?.Candidate;
        var configuration = _host.CreateApplicationConfiguration(
            offsets,
            includeFmax && FmaxAvailable ? FmaxMhz : null,
            source,
            includeFmax);
        if (source is not null &&
            (!OffsetsMatch(source.Offsets, offsets) ||
             (includeFmax && source.FmaxMhz != configuration.FmaxMhz)))
        {
            configuration = configuration with
            {
                SourceKind = "manual",
                SourceReportPath = "",
                SourceCompletedAtUtc = null,
                TargetVoltagesByCcd = new Dictionary<int, double>(),
                LocalConfigurationId = null,
                LocalRevision = null,
                AlgorithmVersion = "",
                LocalConfigurationName = "",
                ObservedVoltageV = null,
                ObservedVoltageAtUtc = null,
                ObservedVoltageSensorId = "",
                ObservedVoltageSensorName = "",
            };
        }
        if (_loadedConfiguration is not null && source is null)
        {
            configuration = configuration with
            {
                SourceKind = _loadedConfiguration.SourceKind,
                SourceReportPath = _loadedConfiguration.SourceReportPath,
                SourceCompletedAtUtc = _loadedConfiguration.SourceCompletedAtUtc,
                TargetVoltagesByCcd =
                    new Dictionary<int, double>(
                        _loadedConfiguration.TargetVoltagesByCcd),
                LocalConfigurationId = _loadedConfiguration.LocalConfigurationId,
                LocalRevision = _loadedConfiguration.LocalRevision,
                AlgorithmVersion = _loadedConfiguration.AlgorithmVersion,
                ApplyFmax = includeFmax && _loadedConfiguration.ApplyFmax,
                LocalConfigurationName = _loadedConfiguration.LocalConfigurationName,
            };
        }
        return configuration;
    }

    private async Task<(
        AppliedConfiguration Configuration,
        bool HardwareMismatch)> CaptureObservedVoltageAsync(
        AppliedConfiguration configuration)
    {
        if (!IsLoadRunning || _latestLoadVoltage is null)
            return (configuration, false);
        var snapshot = await _host.ReadHardwareConfigurationAsync(
            CancellationToken.None);
        var sample = _latestLoadVoltage;
        if (sample is null)
            return (configuration, false);
        var sampleAge = DateTimeOffset.UtcNow - sample.WallTimeUtc;
        if (sampleAge < TimeSpan.FromSeconds(-1) ||
            sampleAge > TimeSpan.FromSeconds(5))
            return (configuration, false);
        if (!string.Equals(
                sample.SensorId,
                _host.ApplicationSelectedSensorId,
                StringComparison.Ordinal))
            return (configuration, false);
        var hardwareMatches =
            OffsetsMatch(configuration.Offsets, snapshot.Offsets) &&
            (configuration.FmaxMhz is null ||
             configuration.FmaxMhz == snapshot.FmaxMhz);
        if (!hardwareMatches)
            return (configuration, true);
        return (configuration with
        {
            ObservedVoltageV = sample.VoltageV,
            ObservedVoltageAtUtc = sample.WallTimeUtc,
            ObservedVoltageSensorId = _host.ApplicationSelectedSensorId,
            ObservedVoltageSensorName = _host.ApplicationSelectedSensorName,
        }, false);
    }

    private void SetSavedStatus()
    {
        StatusText = L[
            ApplyAtStartup
                ? "application_config_saved_boot"
                : "application_config_saved"];
    }

    private static bool OffsetsMatch(
        IReadOnlyDictionary<int, int> expected,
        IReadOnlyDictionary<int, int> actual) =>
        expected.Count == actual.Count &&
        expected.All(pair =>
            actual.TryGetValue(pair.Key, out var value) &&
            value == pair.Value);

    private void Populate(
        IReadOnlyDictionary<int, int> offsets,
        int? fmaxMhz,
        string summary)
    {
        foreach (var row in Ccd0Rows.Concat(Ccd1Rows))
            row.PropertyChanged -= CoreRowPropertyChanged;
        Ccd0Rows.Clear();
        Ccd1Rows.Clear();
        _editorBaseOffsets = new Dictionary<int, int>(offsets);
        _editorBaseFmaxMhz = FmaxAvailable ? fmaxMhz ?? FmaxMhz : null;
        _editorBaseSummary = summary;
        foreach (var pair in offsets.OrderBy(pair => pair.Key))
        {
            var ccdId = _host.ApplicationCcdFor(pair.Key);
            var row = new ApplicationCoreRow
            {
                CoreId = pair.Key,
                CcdId = ccdId,
                Label = $"{L["core"]} {pair.Key}",
                DecreaseAutomationName = L.Format(
                    "application_core_decrease_automation",
                    pair.Key),
                IncreaseAutomationName = L.Format(
                    "application_core_increase_automation",
                    pair.Key),
                Offset = pair.Value,
            };
            row.PropertyChanged += CoreRowPropertyChanged;
            (ccdId == 0 ? Ccd0Rows : Ccd1Rows).Add(row);
        }
        if (fmaxMhz is not null)
            FmaxMhz = fmaxMhz.Value;
        SourceSummary = summary;
        RaisePropertyChanged(nameof(HasCcd1));
        RaisePropertyChanged(nameof(CanEdit));
        RaisePropertyChanged(nameof(CanApplyOffsets));
        RaisePropertyChanged(nameof(CanModifyConfiguration));
        RaisePropertyChanged(nameof(CanReadHardware));
        RaisePropertyChanged(nameof(CanSaveConfiguration));
        RaisePropertyChanged(nameof(CanEditFmax));
        RaisePropertyChanged(nameof(CanApplyFmax));
        RaiseCommandStates();
    }

    private void CoreRowPropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs eventArgs)
    {
        if (eventArgs.PropertyName == nameof(ApplicationCoreRow.Offset))
            UpdateEditorState();
    }

    private void UpdateEditorState()
    {
        RaisePropertyChanged(nameof(IsConfigurationModified));
        SourceSummary = IsConfigurationModified
            ? L["application_user_modified"]
            : _editorBaseSummary;
        RaisePropertyChanged(nameof(CanApplyFmax));
        ApplyFmaxCommand.RaiseCanExecuteChanged();
    }

    private string CandidateDisplayName(ResultApplicationCandidate candidate)
    {
        var kind = candidate.SourceKind switch
        {
            "alignment" => L["application_source_alignment"],
            "default_profile" => L["application_source_default"],
            "target_profile" => L["application_source_target"],
            "user_configuration" => L["application_source_user"],
            "local_configuration" => L["application_source_local"],
            _ => candidate.SourceKind,
        };
        if (candidate.SourceKind == "local_configuration" &&
            !string.IsNullOrWhiteSpace(candidate.ConfigurationName))
        {
            kind = NormalizeLegacyLocalConfigurationName(
                candidate.ConfigurationName.Trim());
        }
        var voltages = candidate.ObservedVoltageV is not null
            ? L.Format(
                "application_observed_voltage",
                candidate.ObservedVoltageV.Value)
            : candidate.TargetVoltagesByCcd.Count == 0
                ? "—"
                : string.Join(
                    " / ",
                    candidate.TargetVoltagesByCcd
                        .OrderBy(pair => pair.Key)
                        .Select(pair => candidate.CcdCount == 1
                            ? $"{pair.Value:F4} V"
                            : $"CCD{pair.Key} {pair.Value:F4} V"));
        var offsets = string.Join(
            ",",
            candidate.Offsets.OrderBy(pair => pair.Key)
                .Select(pair => $"{pair.Key}:{pair.Value}"));
        var fmax = candidate.FmaxMhz is null
            ? "FMax —"
            : $"FMax {candidate.FmaxMhz.Value} MHz";
        return string.Format(
            CultureInfo.CurrentCulture,
            "{0:g} · {1} · {2} · {3} · CO {4}",
            candidate.CompletedAtUtc.ToLocalTime(),
            kind,
            voltages,
            fmax,
            offsets);
    }

    internal static string NormalizeLegacyLocalConfigurationName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return name;
        var match = LegacyVoltageLimitName.Match(name);
        if (!match.Success)
            return name;
        var targets = new[]
            {
                (Ccd: match.Groups["ccd0"],
                    Millivolts: match.Groups["millivolts0"]),
                (Ccd: match.Groups["ccd1"],
                    Millivolts: match.Groups["millivolts1"]),
            }
            .Where(target => target.Ccd.Success)
            .ToArray();
        var normalizedTargets = new string[targets.Length];
        var previousCcd = -1;
        for (var index = 0; index < targets.Length; index++)
        {
            if (!int.TryParse(
                    targets[index].Ccd.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var ccd) ||
                ccd <= previousCcd ||
                !decimal.TryParse(
                    targets[index].Millivolts.Value,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out var millivolts) ||
                millivolts is < 500m or > 2000m)
            {
                return name;
            }
            previousCcd = ccd;
            normalizedTargets[index] =
                $"CCD{ccd} {(millivolts / 1000m).ToString("F3", CultureInfo.InvariantCulture)} V";
        }
        return $"Voltage limit · {string.Join("/", normalizedTargets)}";
    }

    private static readonly Regex LegacyVoltageLimitName = new(
        @"\AVoltage limit · CCD(?<ccd0>[01]) " +
        @"(?<millivolts0>[0-9]{3,4}\.[0-9]{3}) V" +
        @"(?:/CCD(?<ccd1>[01]) " +
        @"(?<millivolts1>[0-9]{3,4}\.[0-9]{3}) V)?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private void RaiseCommandStates()
    {
        ApplyCommand.RaiseCanExecuteChanged();
        ReadHardwareCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        DeleteLocalCommand.RaiseCanExecuteChanged();
        ApplyFmaxCommand.RaiseCanExecuteChanged();
        ToggleLoadCommand.RaiseCanExecuteChanged();
        ToggleHeavyLoadCommand.RaiseCanExecuteChanged();
        ToggleStartupCommand.RaiseCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _heavyLoadLifetime.Cancel();
        Exception? cleanupError = null;
        await _loadGate.WaitAsync();
        try
        {
            try
            {
                await StopLoadCoreAsync(showStoppedStatus: false);
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
            try
            {
                await StopHeavyLoadCoreAsync(showStoppedStatus: false);
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        finally
        {
            _loadGate.Release();
        }
        if (_loadObservation is not null)
        {
            try
            {
                await _loadObservation;
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        if (_heavyLoadObservation is not null)
        {
            try
            {
                await _heavyLoadObservation;
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        _loadGate.Dispose();
        _heavyLoadLifetime.Dispose();
        if (cleanupError is not null)
            throw cleanupError;
    }
}
