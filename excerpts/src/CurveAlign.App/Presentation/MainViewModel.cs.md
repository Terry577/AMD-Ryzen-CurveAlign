# `src/CurveAlign.App/Presentation/MainViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public MainViewModel(IUserInteraction interaction)
    {
        _interaction = interaction;
        _uiContext = SynchronizationContext.Current ?? new SynchronizationContext();
        _applicationRoot = AppContext.BaseDirectory;
        _settingsStore = new SettingsStore(Path.Combine(_applicationRoot, "settings.json"));
        L = new Localizer(UiLanguage.System);
        DetectCommand = new AsyncCommand(DetectEnvironmentAsync, () => !IsBusy, HandleCommandError);
        RefreshSensorsCommand = new AsyncCommand(RefreshSensorsAsync, () => !IsBusy, HandleCommandError);
        ValidateRankingCommand = new RelayCommand(ValidateRanking);
        StartCommand = new AsyncCommand(StartAlignmentAsync, () => !IsBusy, HandleCommandError);
        StopCommand = new RelayCommand(StopAlignment, () => IsBusy);
        SmokeTestCommand = new AsyncCommand(RunSmokeTestAsync, () => !IsBusy && HardwareMode, HandleCommandError);
        DecreaseFmaxCommand = new RelayCommand(() => AdjustFmax(-25), () => !IsBusy && FmaxAvailable);
        IncreaseFmaxCommand = new RelayCommand(() => AdjustFmax(25), () => !IsBusy && FmaxAvailable);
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

    private async Task RefreshSensorsAsync()
    {
        if (!HardwareMode)
        {
            InstallMockSensor();
            return;
        }
        var client = new SensorHelperClient(SensorHelperPath);
        var sensors = await client.EnumerateAsync(CancellationToken.None);
        Sensors.Clear();
        foreach (var sensor in sensors)
            Sensors.Add(new SensorOption(sensor.SensorId, sensor.HardwareName, sensor.SensorName));
        SelectedSensor = Sensors.FirstOrDefault(sensor =>
            sensor.SensorId == _settings.SelectedSensorId) ?? Sensors.FirstOrDefault();
    }

    private void InstallMockSensor()
    {
        Sensors.Clear();
        var sensor = new SensorOption(
            "mock/core-voltage",
            L["simulated_cpu"],
            L["simulated_sensor"]);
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
        var valid = TryParseRanking(count, out _);
        _ = valid
            ? _interaction.ShowInformationAsync(L["ranking_valid"], "CurveAlign")
            : _interaction.ShowErrorAsync(L["ranking_invalid"], L["error"]);
    }

    private async Task RunSmokeTestAsync()
    {
        if (!HardwareMode || _topology is null)
            return;
        if (!_settings.AdvancedModeEnabled &&
            !await _interaction.RequirePhraseAsync(
                L["phrase_prompt"],
                "I UNDERSTAND",
                L["confirm_title"]))
            return;
        if (!await _interaction.ConfirmAsync(
                L["smoke_confirm"],
                L["confirm_title"]))
            return;
        var backend = new RyzenSmuCliBackend(
            _settings.SmuBackend == SmuBackendKind.Arca ? ArcaSmuPath : LegacySmuPath,
            _topology.ToCoreTopology(),
            true,
            _settings.SmuBackend == SmuBackendKind.Legacy);
        _ = await backend.GetOffsetsAsync(CancellationToken.None);
        var first = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        if (!first.Success)
            throw new BackendException(first.Error ?? "Smoke-test zero write failed.");
        await Task.Delay(TimeSpan.FromSeconds(2));
        var final = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        if (!final.Success)
            throw new BackendException(final.Error ?? "Smoke-test final restore failed.");
        await _interaction.ShowInformationAsync(
            L["smoke_complete"],
            "CurveAlign");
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
            row.Status = AlignmentEngine.StatusValue(result.Status);
        }
        foreach (var profile in session.VoltageProfiles)
            AddProfile(profile);
        SortRows();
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
        for (var core = 0; core < count; core++)
            CoreRows.Add(new CoreResultRow
            {
                CoreId = core,
                Rank = core + 1,
                Type = core == 0 ? L["reference_core"] : core == 1 ? L["silver_core"] : L["normal"],
            });
    }

    private void ResetRunState(IReadOnlyList<int> ranking)
    {
        ProfileHeaders.Clear();
        for (var index = 0; index < ranking.Count; index++)
        {
            var row = CoreRows.First(item => item.CoreId == ranking[index]);
            row.Rank = index + 1;
            row.Type = index == 0 ? L["reference_core"] : index == 1 ? L["silver_core"] : L["normal"];
            row.CurrentCo = 0;
            row.TestCo = null;
            row.MeasuredVoltage = null;
            row.ReferenceVoltage = null;
            row.VoltageDelta = null;
            row.Status = "";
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
        "completed" => L["completed"],
        "cancelled" => L["stopped"],
        "restoring_zero" => HardwareMode
            ? (L.Language == UiLanguage.ZhCn ? "正在恢复硬件" : "Restoring hardware")
            : (L.Language == UiLanguage.ZhCn ? "正在收尾" : "Finalizing"),
        "measuring_reference" => L.Language == UiLanguage.ZhCn ? "测量参考" : "Measuring reference",
        "testing_core" => L.Language == UiLanguage.ZhCn ? "测试核心" : "Testing core",
        "sampling" => L.Language == UiLanguage.ZhCn ? "采样" : "Sampling",
        "settling" => L.Language == UiLanguage.ZhCn ? "等待稳定" : "Settling",
        _ => state.Replace('_', ' '),
    };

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

    private void RaiseCommandStates()
    {
        DetectCommand.RaiseCanExecuteChanged();
        RefreshSensorsCommand.RaiseCanExecuteChanged();
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        SmokeTestCommand.RaiseCanExecuteChanged();
        DecreaseFmaxCommand.RaiseCanExecuteChanged();
        IncreaseFmaxCommand.RaiseCanExecuteChanged();
        OpenResultsCommand.RaiseCanExecuteChanged();
        OpenLogsCommand.RaiseCanExecuteChanged();
    }
```
