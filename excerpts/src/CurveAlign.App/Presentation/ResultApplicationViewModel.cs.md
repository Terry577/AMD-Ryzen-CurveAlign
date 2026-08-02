# `src/CurveAlign.App/Presentation/ResultApplicationViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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
            () => CanReadHardware,
            host.HandleResultApplicationError);
        SaveCommand = new AsyncCommand(
            SaveAsync,
            () => CanSaveConfiguration,
            host.HandleResultApplicationError);
        LoadCommand = new AsyncCommand(
            LoadAsync,
            () => !IsWorking,
            host.HandleResultApplicationError);
        DeleteCloudCommand = new AsyncCommand(
            DeleteSelectedCloudConfigurationAsync,
            () => CanDeleteCloudConfiguration,
            host.HandleResultApplicationError);
        ApplyFmaxCommand = new AsyncCommand(
            ApplyFmaxAsync,
            () => CanApplyFmax,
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

    public async Task InitializeAsync()
    {
        IsWorking = true;
        try
        {
            await RefreshStartupTaskStatusAsync();
            var candidates = await _host.LoadCompatibleResultCandidatesAsync(
                CancellationToken.None);
            ReplaceCloudCandidates(candidates);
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
            RaiseCommandStates();
        }
    }

    private async Task ApplyAsync()
    {
        IsWorking = true;
        try
        {
            var configuration = CurrentConfiguration(includeFmax: false);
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
            SetSavedStatus();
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
        var status = await _host.GetApplicationStartupTaskStatusAsync(
            CancellationToken.None);
        ApplyStartupTaskStatus(status);
    }

    private void ApplyStartupTaskStatus(WindowsStartupTaskStatus status)
    {
        ApplyAtStartup = status.IsOperational;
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
                             option.Candidate.CloudConfigurationId ==
                             configuration.CloudConfigurationId)
                         .ToArray())
                Candidates.Remove(existing);
            var candidate = new ResultApplicationCandidate
            {
                Id = $"cloud:{configuration.CloudConfigurationId:N}:" +
                     configuration.CloudRevision,
                CompletedAtUtc = configuration.SavedAtUtc,
                SourceKind = "cloud_configuration",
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
                CloudConfigurationId = configuration.CloudConfigurationId,
                CloudRevision = configuration.CloudRevision,
                AlgorithmVersion = configuration.AlgorithmVersion,
                ApplyFmax = configuration.ApplyFmax,
                ConfigurationName = configuration.CloudConfigurationName,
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

    internal void ReplaceCloudCandidates(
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
        RaisePropertyChanged(nameof(CanModifyConfiguration));
        RaisePropertyChanged(nameof(CanDeleteCloudConfiguration));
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
                CloudConfigurationId = null,
                CloudRevision = null,
                AlgorithmVersion = "",
                CloudConfigurationName = "",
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
                CloudConfigurationId = _loadedConfiguration.CloudConfigurationId,
                CloudRevision = _loadedConfiguration.CloudRevision,
                AlgorithmVersion = _loadedConfiguration.AlgorithmVersion,
                ApplyFmax = includeFmax && _loadedConfiguration.ApplyFmax,
                CloudConfigurationName = _loadedConfiguration.CloudConfigurationName,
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

    internal static string NormalizeLegacyCloudConfigurationName(string name)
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

    private void RaiseCommandStates()
    {
        ApplyCommand.RaiseCanExecuteChanged();
        ReadHardwareCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        LoadCommand.RaiseCanExecuteChanged();
        DeleteCloudCommand.RaiseCanExecuteChanged();
        ApplyFmaxCommand.RaiseCanExecuteChanged();
        ToggleLoadCommand.RaiseCanExecuteChanged();
        ToggleStartupCommand.RaiseCanExecuteChanged();
    }
```
