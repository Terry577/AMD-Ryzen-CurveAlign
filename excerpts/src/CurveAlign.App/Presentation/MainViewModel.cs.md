# `src/CurveAlign.App/Presentation/MainViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public MainViewModel(
        IUserInteraction interaction,
        string? componentRoot = null,
        string? dotnetRoot = null,
        HardwareInfoCache? hardwareInfoCache = null)
    {
        _interaction = interaction;
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();
        _applicationRoot = AppContext.BaseDirectory;
        _componentRoot = Path.GetFullPath(componentRoot ?? _applicationRoot);
        _dotnetRoot = string.IsNullOrWhiteSpace(dotnetRoot)
            ? null
            : Path.GetFullPath(dotnetRoot);
        _settingsStore = new SettingsStore(Path.Combine(_applicationRoot, "settings.json"));
        _hardwareInfoCache = hardwareInfoCache ?? new HardwareInfoCache(
            new HardwareInfoStore(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CurveAlign",
                "hardware-info.json")),
            new ArcaHardwareInfoProvider(ArcaSmuPath, _dotnetRoot));
        L = new Localizer(UiLanguage.System);
        DetectCommand = new AsyncCommand(DetectEnvironmentAsync, () => IsIdle, HandleCommandError);
        RefreshSensorsCommand = new AsyncCommand(RefreshSensorsAsync, () => IsIdle, HandleCommandError);
        ValidateRankingCommand = new RelayCommand(ValidateRanking, () => IsIdle);
        StartCommand = new AsyncCommand(StartAlignmentAsync, () => IsIdle, HandleCommandError);
        StopCommand = new RelayCommand(
            StopAlignment,
            () => IsBusy && !IsSmokeTestRunning);
        SmokeTestCommand = new AsyncCommand(RunSmokeTestAsync, () => IsIdle && HardwareMode, HandleCommandError);
        DecreaseFmaxCommand = new RelayCommand(() => AdjustFmax(-25), () => IsIdle && FmaxAvailable);
        IncreaseFmaxCommand = new RelayCommand(() => AdjustFmax(25), () => IsIdle && FmaxAvailable);
        OpenResultsCommand = new RelayCommand(
            () => _interaction.OpenFolder(_lastReportDirectory ?? ReportsRoot),
            () => Directory.Exists(_lastReportDirectory ?? ReportsRoot));
        OpenLogsCommand = new RelayCommand(
            () => _interaction.OpenFolder(LogsRoot),
            () => Directory.Exists(LogsRoot));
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

    private async Task DetectEnvironmentAsync()
    {
        if (IsBusy)
            return;
        var ownsOperationState = !IsInitializing;
        if (ownsOperationState)
            IsInitializing = true;
        try
        {
            await DetectEnvironmentCoreAsync();
        }
        finally
        {
            if (ownsOperationState)
                IsInitializing = false;
        }
    }

    private async Task RefreshSensorsAsync()
    {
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
        if (!HardwareMode)
        {
            InstallMockSensor();
            return;
        }
        var client = new SensorHelperClient(
            SensorHelperPath,
            dotnetRoot: _dotnetRoot);
        var sensors = await client.EnumerateAsync(CancellationToken.None);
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
    }

    private void InstallMockSensor()
    {
        Sensors.Clear();
        var sensor = new SensorOption(
            "mock/core-voltage",
            "mock/cpu/0",
            L["simulated_cpu"],
            L["simulated_sensor"],
            1.225);
        Sensors.Add(sensor);
        SelectedSensor = sensor;
        if (_system?.IsWindows != true)
        {
            SensorHelperStatus = L["ready"];
            SmuStatus = L["ready"];
        }
    }

    private void ValidateRanking()
    {
        var count = _topology?.PhysicalCores.Count ?? 8;
        if (string.IsNullOrWhiteSpace(RankingText))
        {
            ResetCoreRows(count);
            _ = _interaction.ShowInformationAsync(L["ranking_empty_help"], L["core_ranking"]);
            return;
        }
        if (!TryParseRanking(count, out var ranking))
        {
            _ = _interaction.ShowErrorAsync(L["ranking_invalid"], L["core_ranking"]);
            return;
        }
        ApplyRanking(ranking, measured: false);
        _ = _interaction.ShowInformationAsync(L["ranking_valid"], L["core_ranking"]);
    }

    private void EngineEventEmitted(object? sender, AlignmentEvent message)
    {
        _uiContext.Post(_ => ApplyEngineEvent(message), null);
        if (_logger is not null)
            _ = _logger.WriteAsync(
                message.Name == "voltage_updated" ? "debug" : "info",
                message.Name,
                message.Data);
    }

    internal void PrepareLiveStateForScreenshot()
    {
        if (CoreRows.Count < 3)
            return;
        var offsets = CoreRows.ToDictionary(row => row.CoreId, _ => MinimumCoOffset);
        offsets[2] = -12;
        ApplyEngineEvent(new AlignmentEvent(
            "layout_verified",
            new Dictionary<string, object?> { ["offsets"] = offsets }));
        ApplyEngineEvent(new AlignmentEvent(
            "baseline_completed",
            new Dictionary<string, object?>
            {
                ["core_id"] = 0,
                ["voltage_v"] = 1.2250,
                ["scanned_cores"] = 1,
                ["total_cores"] = CoreRows.Count,
            }));
        ApplyEngineEvent(new AlignmentEvent(
            "reference_selected",
            new Dictionary<string, object?>
            {
                ["core_id"] = 0,
                ["voltage_v"] = 1.2250,
                ["original_rank"] = 1,
            }));
        ApplyEngineEvent(new AlignmentEvent(
            "candidate_started",
            new Dictionary<string, object?>
            {
                ["core_id"] = 2,
                ["offset"] = -12,
                ["reference_voltage_v"] = 1.2250,
            }));
        ApplyEngineEvent(new AlignmentEvent(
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
        var headers = new[] { "1.2250V", "1.2000V", "1.1800V" };
        foreach (var header in headers)
        {
            if (ProfileHeaders.Contains(header))
                continue;
            ProfileHeaders.Add(header);
            ProfileColumnAdded?.Invoke(this, header);
        }
        for (var index = 0; index < CoreRows.Count; index++)
        {
            var row = CoreRows[index];
            row.SetProfile(headers[0], index == 0 ? 0 : -Math.Min(index * 4 + 2, 40));
            row.SetProfile(headers[1], -Math.Min(index * 4 + 6, 40));
            row.SetProfile(headers[2], -Math.Min(index * 4 + 11, 40));
            row.Status = L["matched"];
        }
        PhaseText = L["completed"];
        ResultStatusVisible = false;
    }

    private async Task SaveMeasuredRankingAsync(IReadOnlyList<int> ranking)
    {
        _settings = CollectSettings() with
        {
            CoreRanking = ranking,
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
                string.Join(",", ranking));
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
        foreach (var result in session.Results)
        {
            var row = CoreRows.First(item => item.CoreId == result.PhysicalCoreId);
            row.Rank = result.QualityRank;
            row.TestCo = result.CalculatedOffset;
            row.MeasuredVoltage = result.MeasuredVoltageV;
            row.ReferenceVoltage = result.ReferenceVoltageV;
            row.VoltageDelta = result.VoltageDeltaV;
            row.Status = TranslateStatus(AlignmentEngine.StatusValue(result.Status));
        }
        foreach (var profile in session.VoltageProfiles)
            AddProfile(profile);
        SortRows();
        ResultStatusVisible = false;
    }

    private void AddProfile(VoltageProfileResult profile)
    {
        var header = $"{profile.TargetVoltageV:F4}V";
        if (!ProfileHeaders.Contains(header))
        {
            ProfileHeaders.Add(header);
            ProfileColumnAdded?.Invoke(this, header);
        }
        foreach (var result in profile.Results)
            CoreRows.First(row => row.CoreId == result.PhysicalCoreId)
                .SetProfile(header, result.Offset);
    }

    private bool TryParseRanking(int coreCount, out IReadOnlyList<int> ranking)
    {
        var parsed = RankingText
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
        var valid = values.Length == coreCount &&
                    values.Distinct().Count() == coreCount &&
                    values.Order().SequenceEqual(Enumerable.Range(0, coreCount));
        ranking = valid ? values : [];
        return valid;
    }

    private void ResetCoreRows(int count)
    {
        CoreRows.Clear();
        var hasRanking = TryParseRanking(count, out var ranking);
        for (var core = 0; core < count; core++)
        {
            var rank = hasRanking ? ranking.ToList().IndexOf(core) + 1 : core + 1;
            var row = new CoreResultRow
            {
                CoreId = core,
                Rank = rank,
                Status = L["waiting"],
            };
            row.SetBaseType(!hasRanking
                ? L["pending_core"]
                : rank == 1 ? L["gold_core"] : rank == 2 ? L["silver_core"] : L["normal"]);
            CoreRows.Add(row);
        }
        SortRows();
    }

    private void ResetRunState(IReadOnlyList<int> ranking, bool rankingPendingMeasurement)
    {
        ProfileHeaders.Clear();
        ProfileColumnsReset?.Invoke(this, EventArgs.Empty);
        ResultStatusVisible = true;
        _reverseSearchCoreId = null;
        for (var index = 0; index < ranking.Count; index++)
        {
            var row = CoreRows.First(item => item.CoreId == ranking[index]);
            row.Rank = index + 1;
            row.SetBaseType(rankingPendingMeasurement
                ? L["pending_core"]
                : index == 0 ? L["gold_core"] : index == 1 ? L["silver_core"] : L["normal"]);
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

    private void ApplyRanking(IReadOnlyList<int> ranking, bool measured)
    {
        for (var index = 0; index < ranking.Count; index++)
        {
            var row = CoreRows.First(item => item.CoreId == ranking[index]);
            row.Rank = index + 1;
            row.SetBaseType(index == 0
                ? L[measured ? "measured_gold" : "gold_core"]
                : index == 1
                    ? L[measured ? "measured_silver" : "silver_core"]
                    : L["normal"]);
        }
        SortRows();
    }

    private void SortRows()
    {
        var ordered = ResultOrder == "core"
            ? CoreRows.OrderBy(row => row.CoreId).ToArray()
            : CoreRows.OrderBy(row => row.Rank).ToArray();
        for (var index = 0; index < ordered.Length; index++)
            CoreRows.Move(CoreRows.IndexOf(ordered[index]), index);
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

    private void AdjustFmax(int delta)
    {
        var candidate = SelectedFmaxMhz + delta;
        if (candidate is >= 25 and <= 0xFFFFF)
            SelectedFmaxMhz = candidate;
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
        "restoring_zero" => HardwareMode
            ? (L.Language == UiLanguage.ZhCn ? "恢复硬件设置" : "Restoring hardware settings")
            : (L.Language == UiLanguage.ZhCn ? "恢复模拟设置" : "Restoring simulated settings"),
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

    private async Task ValidateCurrentHardwareEnvironmentAsync(
        bool requireSelectedSensor)
    {
        if (!HardwareEnvironmentReady(requireComponents: true) ||
            _topology is null)
            throw new InvalidOperationException(L["hardware_requirements"]);
        var backend = new RyzenSmuCliBackend(
            _settings.SmuBackend == SmuBackendKind.Arca ? ArcaSmuPath : LegacySmuPath,
            _topology.ToCoreTopology(),
            false,
            _settings.SmuBackend == SmuBackendKind.Legacy,
            dotnetRoot: _dotnetRoot);
        _ = await backend.ValidateTopologyAsync(CancellationToken.None);
        if (!requireSelectedSensor)
            return;
        if (SelectedSensor is null)
            throw new SensorException(L["select_sensor"]);
        var sensors = await new SensorHelperClient(
                SensorHelperPath,
                dotnetRoot: _dotnetRoot)
            .EnumerateAsync(CancellationToken.None);
        if (!sensors.Any(sensor =>
                sensor.SensorId == SelectedSensor.SensorId &&
                sensor.HardwareId == SelectedSensor.HardwareId &&
                sensor.SensorName == SelectedSensor.SensorName &&
                sensor.CurrentValueV is > 0 &&
                double.IsFinite(sensor.CurrentValueV.Value)))
            throw new SensorException(L["select_sensor"]);
    }

    private void RaiseCommandStates()
    {
        DetectCommand.RaiseCanExecuteChanged();
        RefreshSensorsCommand.RaiseCanExecuteChanged();
        ValidateRankingCommand.RaiseCanExecuteChanged();
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        SmokeTestCommand.RaiseCanExecuteChanged();
        DecreaseFmaxCommand.RaiseCanExecuteChanged();
        IncreaseFmaxCommand.RaiseCanExecuteChanged();
        OpenResultsCommand.RaiseCanExecuteChanged();
        OpenLogsCommand.RaiseCanExecuteChanged();
    }
```
