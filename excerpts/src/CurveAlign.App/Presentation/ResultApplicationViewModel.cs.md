# `src/CurveAlign.App/Presentation/ResultApplicationViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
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
        ToggleStartupCommand.RaiseCanExecuteChanged();
    }
```
