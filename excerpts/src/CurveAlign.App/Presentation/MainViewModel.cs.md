# `src/CurveAlign.App/Presentation/MainViewModel.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    private void SetVoltageSourceStatus(bool ready)
    {
        _voltageSourceReady = ready;
        VoltageSourceStatus =
            $"{VoltageSourceName(_settings)} · " +
            (ready ? L["ready"] : L["not_ready"]);
    }

    public void SelectCcd(int ccdId)
    {
        if (!IsIdle || ccdId < 0 || ccdId >= (_ccdTopology?.CcdCount ?? 1))
            return;
        SelectCcdCore(ccdId);
    }

    internal void PrepareResultApplicationForScreenshot()
    {
        const int coreCount = 16;
        var topology = CoreTopology.Create(
            Enumerable.Range(0, coreCount).ToDictionary(
                core => core,
                core => (IEnumerable<int>)[core, core + coreCount]));
        _hardwareCcdTopology = CoreCcdTopology.Create(
            topology,
            2,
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

    private bool IsCompatibleCloudConfiguration(
        DeviceConfiguration configuration)
    {
        try
        {
            ValidateCloudConfigurationCompatibility(configuration);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    internal async Task<LightLoadMonitorSession?> StartApplicationLightLoadAsync(
        CancellationToken cancellationToken)
    {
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
                L["application_load_warning_title"]))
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
            await session.DisposeAsync();
            throw;
        }
    }

    internal AppliedConfiguration CreateApplicationConfiguration(
        IReadOnlyDictionary<int, int> offsets,
        int? fmaxMhz,
        ResultApplicationCandidate? source)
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
            FmaxMhz = fmaxMhz,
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
            ApplyFmax = source?.ApplyFmax ?? false,
            CloudConfigurationId = source?.CloudConfigurationId,
            CloudRevision = source?.CloudRevision,
            AlgorithmVersion = source?.AlgorithmVersion ?? "",
            CloudConfigurationName = source?.ConfigurationName ?? "",
        };
        ApplicationConfigStore.Validate(configuration);
        ValidateApplicationConfigurationCompatibility(configuration);
        return configuration;
    }

    internal async Task<WindowsStartupTaskStatus> SaveActiveApplicationConfigAsync(
        AppliedConfiguration configuration,
        bool applyAtStartup,
        bool applyFmaxAtStartup,
        CancellationToken cancellationToken)
    {
        configuration = await ActivateAndCacheConfigurationAsync(
            configuration,
            cancellationToken);
        return await ConfigureApplicationStartupAsync(
            applyAtStartup,
            applyFmaxAtStartup,
            configuration,
            cancellationToken);
    }

    internal async Task<WindowsStartupTaskStatus> SetApplicationStartupEnabledAsync(
        bool enabled,
        bool applyFmaxAtStartup,
        AppliedConfiguration? configuration,
        CancellationToken cancellationToken)
    {
        if (enabled && configuration is not null)
        {
            configuration = await ActivateAndCacheConfigurationAsync(
                configuration,
                cancellationToken);
        }
        return await ConfigureApplicationStartupAsync(
            enabled,
            applyFmaxAtStartup,
            configuration,
            cancellationToken);
    }

    internal async Task<bool> ApplyHardwareFmaxAsync(
        AppliedConfiguration configuration,
        CancellationToken cancellationToken)
    {
        ValidateApplicationConfigurationCompatibility(configuration);
        var fmaxMhz = configuration.FmaxMhz ??
                      throw new InvalidOperationException(
                          L["application_fmax_unavailable"]);
        EnsureHardwareApplicationReady();
        IsInitializing = true;
        try
        {
            if (!await EnsureClientVersionAllowedAsync(cancellationToken))
                return false;
            if (!ApplicationFmaxAvailable)
                throw new InvalidOperationException(L["application_fmax_unavailable"]);
            HardwareSafety.ValidateFmax(fmaxMhz);
            var previewBackend = CreateApplicationBackend(hardwareWritesEnabled: false);
            _ = await previewBackend.ValidateTopologyAsync(cancellationToken);
            var current = await previewBackend.GetFmaxAsync(cancellationToken);
            if ((RequiresPhraseConfirmation &&
                 !await _interaction.RequirePhraseAsync(
                     L["application_apply_phrase"],
                     "I UNDERSTAND",
                     L["application_fmax_title"])) ||
                !await _interaction.ConfirmAsync(
                    L.Format("application_fmax_warning", current, fmaxMhz),
                    L["application_fmax_title"]))
            {
                return false;
            }

            try
            {
                var backend = CreateApplicationBackend(hardwareWritesEnabled: true);
                _ = await backend.ValidateTopologyAsync(cancellationToken);
                var result = await HardwareConfigurationApplier.ApplyFmaxAsync(
                    backend,
                    fmaxMhz,
                    cancellationToken);
                await WriteApplicationAuditAsync(
                    "apply_fmax",
                    true,
                    configuration,
                    null,
                    null,
                    result.PreviousFmaxMhz,
                    result.AppliedFmaxMhz,
                    null);
                SelectedFmaxMhz = result.AppliedFmaxMhz;
                _detectedFmaxMhz = result.AppliedFmaxMhz;
                await _interaction.ShowInformationAsync(
                    L["application_fmax_complete"],
                    L["application_fmax_title"]);
                return true;
            }
            catch (Exception exception)
            {
                await WriteApplicationAuditAsync(
                    "apply_fmax",
                    false,
                    configuration,
                    null,
                    null,
                    current,
                    fmaxMhz,
                    exception);
                throw;
            }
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
            await RestoreConfiguredHardwareModeAsync();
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

    private async Task RestoreConfiguredHardwareModeAsync()
    {
        if (!_settings.HardwareModeEnabled ||
            !HardwareEnvironmentReady(requireComponents: true) ||
            _hardwareCcdTopology is null)
            return;
        try
        {
            await ValidateCurrentHardwareEnvironmentAsync(requireSelectedSensor: false);
            HardwareMode = true;
            ApplyCcdTopology(_hardwareCcdTopology, useSavedRanking: true);
            ApplyHardwareProcessorSummary();
            await RefreshSensorsCoreAsync();
            if (Sensors.Count == 0)
                throw new SensorException(
                    "The selected voltage source did not return a usable sensor.");
        }
        catch (Exception exception)
        {
            HardwareMode = false;
            ConfigureMockTopology(_simulatedCoreCount);
            InstallMockSensor();
            await _interaction.ShowErrorAsync(exception.Message, L["error"]);
        }
    }

    private void ApplyRuntimeHardwareInformation(
        HardwareInfoSnapshot snapshot)
    {
        snapshot.Validate();
        _runtimeHardwareInfo = snapshot;
        _hardwareCpu = snapshot.ToCpuInfo();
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
        if (HardwareMode)
            ApplyHardwareProcessorSummary();
        _smuCoreTopology = _topology is null
            ? null
            : SmuSchedulerTopologyBuilder.Create(
                snapshot.Topology,
                _topology);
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

    private void InstallMockSensor()
    {
        Sensors.Clear();
        foreach (var coreCount in new[] { 6, 8, 12, 16 })
            Sensors.Add(new SensorOption(
                "mock/core-voltage",
                $"mock/cpu/{coreCount}",
                L.Format("simulated_cpu_cores", coreCount),
                L["simulated_sensor"],
                1.225));
        SelectedSensor = Sensors.First(sensor =>
            sensor.HardwareId == $"mock/cpu/{_simulatedCoreCount}");
        if (_system?.IsWindows != true)
        {
            _voltageSourceReady = true;
            VoltageSourceStatus =
                L.Language == UiLanguage.ZhCn
                    ? "模拟电压 · 已就绪"
                    : "Mock voltage · Ready";
            SmuStatus = L["ready"];
        }
    }

    private void ConfigureHardwareCcdTopology(HardwareInfoSnapshot snapshot)
    {
        if (_smuCoreTopology is null)
        {
            _hardwareCcdTopology = null;
            return;
        }

        try
        {
            _hardwareCcdTopology = HardwareCcdTopologyBuilder.Create(
                _smuCoreTopology,
                snapshot.Topology,
                _arcaTopologyValidation);
            if (HardwareMode)
                ApplyCcdTopology(_hardwareCcdTopology, useSavedRanking: true);
        }
        catch (BackendException exception)
        {
            _hardwareCcdTopology = null;
            _hardwareInfoError = exception.Message;
            throw;
        }
    }

    private void ConfigureMockTopology(int coreCount)
    {
        if (coreCount is not (6 or 8 or 12 or 16))
            throw new ArgumentOutOfRangeException(nameof(coreCount));
        _simulatedCoreCount = coreCount;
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
        ProcessorName = L.Format("simulated_cpu_cores", coreCount);
        CoreThreadText = $"{coreCount} / {coreCount * 2}";
        ApplyCcdTopology(ccdTopology, useSavedRanking: false);
    }

    internal void PrepareDualCcdForScreenshot(int ccdId)
    {
        if (HardwareMode)
            return;
        ConfigureMockTopology(16);
        InstallMockSensor();
        foreach (var simulatedCcd in Enumerable.Range(0, _ccdTopology?.CcdCount ?? 1))
        {
            var ranking = _ccdTopology!.CoreIdsFor(simulatedCcd);
            _rankingByCcd[simulatedCcd] = string.Join(",", ranking);
            ApplyRanking(ranking, measured: false, simulatedCcd);
        }
        _rankingText = _rankingByCcd[0];
        SelectCcdCore(ccdId);
        RaisePropertyChanged(nameof(RankingText));
    }

    private static bool TryGetSimulatedCoreCount(
        SensorOption? sensor,
        out int coreCount)
    {
        const string prefix = "mock/cpu/";
        coreCount = 0;
        var hardwareId = sensor?.HardwareId ?? "";
        return hardwareId.StartsWith(prefix, StringComparison.Ordinal) &&
               int.TryParse(
                   hardwareId[prefix.Length..],
                   NumberStyles.None,
                   CultureInfo.InvariantCulture,
                   out coreCount) &&
               coreCount is 6 or 8 or 12 or 16;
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

    internal void PrepareLiveStateForScreenshot()
    {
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
        ResultStatusVisible = false;
    }

    private async Task SaveMeasuredRankingAsync()
    {
        if (!HardwareMode)
            return;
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
        return ReportClientDiagnosticAsync(
            stage,
            subsystem,
            code,
            blocking: true,
            exception);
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

    private void EnsureHardwareApplicationReady()
    {
        if (!HardwareMode || !HardwareApplicationEnvironmentReady())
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

    private async Task ValidateCurrentHardwareEnvironmentAsync(
        bool requireSelectedSensor)
    {
        if (!HardwareEnvironmentReady(requireComponents: true) ||
            _topology is null ||
            _smuCoreTopology is null)
        {
            var failure = DescribeHardwareReadinessFailure();
            await ReportClientDiagnosticAsync(
                "preflight",
                failure.Subsystem,
                failure.Code,
                blocking: true);
            throw new InvalidOperationException(L["hardware_requirements"]);
        }
        if (_hardwareCcdTopology is null)
        {
            await ReportClientDiagnosticAsync(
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
            _ = await backend.ValidateTopologyAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            await ReportClientDiagnosticAsync(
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
            await ReportClientDiagnosticAsync(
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
            await ReportClientDiagnosticAsync(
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
            await ReportClientDiagnosticAsync(
                "preflight",
                "voltage",
                "selected_voltage_sensor_unavailable",
                blocking: true);
            throw new SensorException(L["select_sensor"]);
        }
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
        DecreaseFmaxCommand.RaiseCanExecuteChanged();
        IncreaseFmaxCommand.RaiseCanExecuteChanged();
        OpenResultsCommand.RaiseCanExecuteChanged();
        OpenLogsCommand.RaiseCanExecuteChanged();
    }
```
