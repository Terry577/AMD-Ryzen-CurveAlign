# `src/CurveAlign.App/Presentation/ResultApplicationViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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
        RaisePropertyChanged(nameof(CanApplyOffsets));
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
```
