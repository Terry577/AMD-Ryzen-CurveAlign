using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.App.Startup;

namespace CurveAlign.App.Presentation;

public sealed record ResultCandidateOption(
    ResultApplicationCandidate Candidate,
    string DisplayName);

public sealed class ApplicationCoreRow : ObservableObject
{
    private int _offset;

    public required int CoreId { get; init; }
    public required int CcdId { get; init; }
    public required string Label { get; init; }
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
    private Task? _loadObservation;
    private VoltageSample? _latestLoadVoltage;
    private int _fmaxMhz;
    private bool _applyAtStartup;
    private bool _applyFmaxAtStartup;
    private bool _isWorking;
    private bool _isLoadRunning;
    private bool _isLoadTransitioning;
    private bool _disposed;
    private string _liveVoltageText = "—";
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
            () => CanEdit,
            host.HandleResultApplicationError);
        ReadHardwareCommand = new AsyncCommand(
            ReadHardwareAsync,
            () => CanEdit,
            host.HandleResultApplicationError);
        SaveCommand = new AsyncCommand(
            SaveAsync,
            () => CanEdit,
            host.HandleResultApplicationError);
        LoadCommand = new AsyncCommand(
            LoadAsync,
            () => !IsWorking,
            host.HandleResultApplicationError);
        ApplyFmaxCommand = new AsyncCommand(
            ApplyFmaxAsync,
            () => CanEdit && FmaxAvailable,
            host.HandleResultApplicationError);
        ToggleLoadCommand = new AsyncCommand(
            ToggleLoadAsync,
            () => !IsWorking && !IsLoadTransitioning,
            host.HandleResultApplicationError);
        ToggleStartupCommand = new AsyncCommand(
            UpdateStartupTaskAsync,
            () => !IsWorking,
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
    public AsyncCommand ApplyFmaxCommand { get; }
    public AsyncCommand ToggleLoadCommand { get; }
    public AsyncCommand ToggleStartupCommand { get; }
    public string OffsetRangeText => $"{_host.ApplicationMinimumOffset} … 0";
    public bool HasCcd1 => Ccd1Rows.Count != 0;
    public bool FmaxAvailable => _host.ApplicationFmaxAvailable;
    public bool CanEdit => !IsWorking && Ccd0Rows.Count != 0;
    public bool CanEditFmax => CanEdit && FmaxAvailable;
    public bool HasActiveLoadSession => _loadSession is not null;
    public bool IsLoadRunning
    {
        get => _isLoadRunning;
        private set
        {
            if (!SetProperty(ref _isLoadRunning, value))
                return;
            RaisePropertyChanged(nameof(IsLoadVoltageVisible));
            RaisePropertyChanged(nameof(LoadButtonText));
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
            RaisePropertyChanged(nameof(CanEditFmax));
            RaiseCommandStates();
        }
    }
    public ResultCandidateOption? SelectedCandidate
    {
        get => _selectedCandidate;
        set
        {
            if (!SetProperty(ref _selectedCandidate, value) || value is null)
                return;
            _loadedConfiguration = null;
            Populate(
                value.Candidate.Offsets,
                value.Candidate.FmaxMhz,
                value.DisplayName);
        }
    }
    public int FmaxMhz
    {
        get => _fmaxMhz;
        set => SetProperty(ref _fmaxMhz, value);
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
        IsWorking = true;
        try
        {
            await RefreshStartupTaskStatusAsync();
            var candidates = await _host.LoadCompatibleResultCandidatesAsync(
                CancellationToken.None);
            foreach (var candidate in candidates)
                Candidates.Add(new ResultCandidateOption(
                    candidate,
                    CandidateDisplayName(candidate)));
            if (Candidates.Count != 0)
            {
                SelectedCandidate = Candidates[0];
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
            RaiseCommandStates();
        }
    }

    internal void PrepareForScreenshot()
    {
        var offsets = Enumerable.Range(0, 16).ToDictionary(
            core => core,
            core => core % 8 == 0 ? 0 : -Math.Min(7 + (core % 8 - 1) * 4, 40));
        var candidate = new ResultApplicationCandidate
        {
            Id = "screenshot",
            CompletedAtUtc = new DateTimeOffset(2026, 7, 29, 5, 30, 0, TimeSpan.Zero),
            SourceKind = "target_profile",
            SourceReportPath = @"reports\session-20260729-153000\result.json",
            CpuManufacturer = "AuthenticAMD",
            CpuModel = "AMD Ryzen 9 9950X 16-Core Processor",
            PhysicalCoreCount = 16,
            LogicalProcessorCount = 32,
            CcdCount = 2,
            CoreToCcd = Enumerable.Range(0, 16).ToDictionary(
                core => core,
                core => core / 8),
            Offsets = offsets,
            TargetVoltagesByCcd = new Dictionary<int, double>
            {
                [0] = 1.18,
                [1] = 1.18,
            },
            FmaxMhz = 5250,
        };
        var option = new ResultCandidateOption(candidate, CandidateDisplayName(candidate));
        Candidates.Add(option);
        SelectedCandidate = option;
        ApplyAtStartup = true;
        ApplyFmaxAtStartup = true;
        IsLoadRunning = true;
        LiveVoltageText = "1.0960 V";
        StartupTaskStatusText = L["application_startup_task_ready"];
        StatusText = L["application_config_loaded"];
    }

    public void AdjustCore(ApplicationCoreRow row, int delta)
    {
        if (!CanEdit)
            return;
        row.Offset = Math.Clamp(
            row.Offset + delta,
            ProductLimits.MinimumCoOffset,
            ProductLimits.MaximumCoOffset);
    }

    public void AdjustCcd(int ccdId, int delta)
    {
        if (!CanEdit)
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
        IsWorking = true;
        try
        {
            var configuration = CurrentConfiguration();
            if (await _host.ApplyHardwareOffsetsAsync(
                    configuration,
                    CancellationToken.None))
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
        IsWorking = true;
        try
        {
            if (await _host.ApplyHardwareFmaxAsync(
                    FmaxMhz,
                    CancellationToken.None))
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
        await _loadGate.WaitAsync();
        try
        {
            if (_loadSession is null)
                await StartLoadAsync();
            else
                await StopLoadCoreAsync(showStoppedStatus: true);
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private async Task StartLoadAsync()
    {
        IsLoadTransitioning = true;
        try
        {
            var session = await _host.StartApplicationLightLoadAsync(
                CancellationToken.None);
            if (session is null)
                return;
            session.VoltageUpdated += LoadVoltageUpdated;
            _loadSession = session;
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
            session.VoltageUpdated -= LoadVoltageUpdated;
            _loadSession = null;
            _latestLoadVoltage = null;
            IsLoadRunning = false;
            LiveVoltageText = "—";
            try
            {
                await session.DisposeAsync();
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
        if (failure is null)
            return;

        await _loadGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_loadSession, session))
                return;
            session.VoltageUpdated -= LoadVoltageUpdated;
            _loadSession = null;
            _latestLoadVoltage = null;
            IsLoadRunning = false;
            LiveVoltageText = "—";
            StatusText = L["application_load_failed"];
            try
            {
                await session.DisposeAsync();
            }
            catch
            {
                // The original monitor failure is the actionable error.
            }
        }
        finally
        {
            _loadGate.Release();
        }
        _host.HandleResultApplicationError(failure);
    }

    private void LoadVoltageUpdated(VoltageSample sample)
    {
        _uiContext.Post(_ =>
        {
            if (_loadSession is not null && IsLoadRunning)
            {
                _latestLoadVoltage = sample;
                LiveVoltageText = $"{sample.VoltageV:F4} V";
            }
        }, null);
    }

    private async Task ReadHardwareAsync()
    {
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
        IsWorking = true;
        try
        {
            var capture = await CaptureObservedVoltageAsync(
                CurrentConfiguration());
            var configuration = capture.Configuration;
            var startupStatus = await _host.SaveActiveApplicationConfigAsync(
                configuration,
                ApplyAtStartup,
                ApplyFmaxAtStartup,
                CancellationToken.None);
            ApplyStartupTaskStatus(startupStatus);
            _loadedConfiguration = configuration;
            SetSavedStatus(configuration, capture.HardwareMismatch);
        }
        finally
        {
            IsWorking = false;
        }
    }

    private async Task UpdateStartupTaskAsync()
    {
        IsWorking = true;
        try
        {
            var capture = ApplyAtStartup
                ? await CaptureObservedVoltageAsync(CurrentConfiguration())
                : (Configuration: (AppliedConfiguration?)null, HardwareMismatch: false);
            var status = await _host.SetApplicationStartupEnabledAsync(
                ApplyAtStartup,
                ApplyFmaxAtStartup,
                capture.Configuration,
                CancellationToken.None);
            ApplyStartupTaskStatus(status);
            if (capture.Configuration is not null)
                SetSavedStatus(
                    capture.Configuration,
                    capture.HardwareMismatch);
            else
                StatusText = L["application_startup_task_removed"];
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
        var status = await _host.GetApplicationStartupTaskStatusAsync(
            CancellationToken.None);
        ApplyStartupTaskStatus(status);
    }

    private void ApplyStartupTaskStatus(WindowsStartupTaskStatus status)
    {
        ApplyAtStartup = status.Exists && status.Enabled;
        ApplyFmaxAtStartup =
            ApplyAtStartup && _host.ApplyFmaxAtStartup;
        StartupTaskStatusText = L[
            !status.Exists
                ? "application_startup_task_missing"
                : status.IsOperational
                    ? "application_startup_task_ready"
                    : status.Enabled
                        ? "application_startup_task_mismatch"
                        : "application_startup_task_disabled"];
    }

    private async Task LoadAsync()
    {
        IsWorking = true;
        try
        {
            var configuration = await _host.LoadActiveApplicationConfigAsync(
                CancellationToken.None);
            if (configuration is null)
                throw new InvalidDataException(L["application_saved_config_missing"]);
            foreach (var existing in Candidates
                         .Where(option =>
                             option.Candidate.SourceKind == "user_configuration")
                         .ToArray())
                Candidates.Remove(existing);
            var candidate = new ResultApplicationCandidate
            {
                Id = $"user-configuration:{configuration.SavedAtUtc:O}",
                CompletedAtUtc = configuration.SavedAtUtc,
                SourceKind = "user_configuration",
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

    private AppliedConfiguration CurrentConfiguration()
    {
        var offsets = Ccd0Rows
            .Concat(Ccd1Rows)
            .OrderBy(row => row.CoreId)
            .ToDictionary(row => row.CoreId, row => row.Offset);
        Limits.ValidateOffsets(offsets);
        var source = SelectedCandidate?.Candidate;
        var configuration = _host.CreateApplicationConfiguration(
            offsets,
            FmaxAvailable ? FmaxMhz : null,
            source);
        if (source is not null &&
            (!OffsetsMatch(source.Offsets, offsets) ||
             source.FmaxMhz != configuration.FmaxMhz))
        {
            configuration = configuration with
            {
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

    private void SetSavedStatus(
        AppliedConfiguration configuration,
        bool hardwareMismatch)
    {
        if (hardwareMismatch)
        {
            StatusText = L["application_config_saved_voltage_mismatch"];
            return;
        }
        if (configuration.ObservedVoltageV is not null)
        {
            StatusText = L.Format(
                ApplyAtStartup
                    ? "application_config_saved_voltage_boot"
                    : "application_config_saved_voltage",
                configuration.ObservedVoltageV.Value);
            return;
        }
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
        Ccd0Rows.Clear();
        Ccd1Rows.Clear();
        foreach (var pair in offsets.OrderBy(pair => pair.Key))
        {
            var ccdId = _host.ApplicationCcdFor(pair.Key);
            var row = new ApplicationCoreRow
            {
                CoreId = pair.Key,
                CcdId = ccdId,
                Label = $"{L["core"]} {pair.Key}",
                Offset = pair.Value,
            };
            (ccdId == 0 ? Ccd0Rows : Ccd1Rows).Add(row);
        }
        if (fmaxMhz is not null)
            FmaxMhz = fmaxMhz.Value;
        SourceSummary = summary;
        RaisePropertyChanged(nameof(HasCcd1));
        RaisePropertyChanged(nameof(CanEdit));
        RaisePropertyChanged(nameof(CanEditFmax));
        RaiseCommandStates();
    }

    private string CandidateDisplayName(ResultApplicationCandidate candidate)
    {
        var kind = candidate.SourceKind switch
        {
            "alignment" => L["application_source_alignment"],
            "default_profile" => L["application_source_default"],
            "target_profile" => L["application_source_target"],
            "user_configuration" => L["application_source_user"],
            _ => candidate.SourceKind,
        };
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

    private void RaiseCommandStates()
    {
        ApplyCommand.RaiseCanExecuteChanged();
        ReadHardwareCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        ApplyFmaxCommand.RaiseCanExecuteChanged();
        ToggleLoadCommand.RaiseCanExecuteChanged();
        ToggleStartupCommand.RaiseCanExecuteChanged();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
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
        _loadGate.Dispose();
        if (cleanupError is not null)
            throw cleanupError;
    }
}
