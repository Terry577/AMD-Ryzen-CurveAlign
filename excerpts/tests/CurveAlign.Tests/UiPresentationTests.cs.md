# `tests/CurveAlign.Tests/UiPresentationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task VoltageSamplesUpdateTheActiveTableRowImmediately()
    {
        await using var viewModel = CreateViewModel();
        var row = Row(2);
        viewModel.CoreRows.Add(row);

        viewModel.ApplyEngineEvent(Event(
            "voltage_updated",
            ("core_id", 2),
            ("offset", -17),
            ("voltage_v", 1.2084),
            ("reference_voltage_v", 1.2120),
            ("sample_count", 3),
            ("required_samples", 21)));

        Assert.Equal(-17, row.TestCo);
        Assert.Equal(1.2084, row.MeasuredVoltage);
        Assert.Equal(1.2120, row.ReferenceVoltage);
        Assert.Equal(-0.0036, row.VoltageDelta!.Value, 6);
        Assert.Equal("3 / 21", viewModel.SampleProgressText);
    }

    public async Task BaselineCompletionUpdatesTheMeasuredCoreRow()
    {
        await using var viewModel = CreateViewModel();
        var row = Row(1);
        row.CurrentCo = -40;
        viewModel.CoreRows.Add(row);

        viewModel.ApplyEngineEvent(Event(
            "baseline_completed",
            ("core_id", 1),
            ("voltage_v", 1.2250),
            ("scanned_cores", 2),
            ("total_cores", 8)));

        Assert.Equal(0, row.CurrentCo);
        Assert.Equal(0, row.TestCo);
        Assert.Equal(1.2250, row.MeasuredVoltage);
        Assert.Null(row.ReferenceVoltage);
        Assert.Equal("1.2250 V", viewModel.CurrentVoltageText);
    }

    public async Task SuccessfulRestoreDisplaysEveryOriginalPerCoreCo()
    {
        await using var viewModel = CreateViewModel();
        foreach (var core in Enumerable.Range(0, 4))
        {
            var row = Row(core);
            row.CurrentCo = core == 1 ? 0 : -40;
            viewModel.CoreRows.Add(row);
        }
        var restoredOffsets = new Dictionary<int, int>
        {
            [0] = 10,
            [1] = 0,
            [2] = -5,
            [3] = 6,
        };

        viewModel.ApplyEngineEvent(Event(
            "restore_completed",
            ("success", true),
            ("offsets", restoredOffsets)));

        Assert.All(
            viewModel.CoreRows,
            row => Assert.Equal(restoredOffsets[row.CoreId], row.CurrentCo));
        Assert.Equal("—", viewModel.CurrentCoText);
    }

    public async Task ApplicationFmaxDoesNotReplaceTheMainCatalogFmax()
    {
        await using var host = CreateViewModel(isScreenshotMode: true);
        Assert.Equal("—", host.MainFmaxText);
        await host.InitializeAsync();

        Assert.Equal(5225, host.SelectedFmaxMhz);
        Assert.Equal("5225 MHz", host.MainFmaxText);
        host.UpdateApplicationDefaultFmax(5350);
        Assert.Equal(5225, host.SelectedFmaxMhz);
        Assert.Equal("5225 MHz", host.MainFmaxText);

        await using var editor = new ResultApplicationViewModel(host);
        Assert.Equal(5350, editor.FmaxMhz);
        Assert.True(editor.CanEditFmax);
    }

    public async Task MissingCatalogNeverDisplaysTheDefaultAsAStandardFmax()
    {
        await using var host = CreateViewModel(isScreenshotMode: true);
        await host.InitializeAsync();

        host.MarkFmaxCatalogUnavailable();
        Assert.Equal("—", host.MainFmaxText);
        await using (var unavailableEditor = new ResultApplicationViewModel(host))
        {
            Assert.False(unavailableEditor.CanEditFmax);
        }

        host.SetApplicationDefaultFmax(5275);
        Assert.Equal("—", host.MainFmaxText);
        await using var fallbackEditor = new ResultApplicationViewModel(host);
        Assert.Equal(5275, fallbackEditor.FmaxMhz);
        Assert.True(fallbackEditor.CanEditFmax);
    }

    public async Task ResultApplicationDisplaysTheRecordedFmax()
    {
        await using var host = CreateViewModel(isScreenshotMode: true);
        host.PrepareResultApplicationForScreenshot();
        await using var viewModel = new ResultApplicationViewModel(host);

        viewModel.PrepareForScreenshot();

        Assert.Contains(
            "FMax 5250 MHz",
            Assert.Single(viewModel.Candidates).DisplayName,
            StringComparison.Ordinal);
        Assert.False(viewModel.IsLoadRunning);
        Assert.True(viewModel.IsHeavyLoadRunning);
        Assert.True(viewModel.IsHeavyTelemetryVisible);
        Assert.Equal("00:18:42", viewModel.HeavyElapsedText);
        Assert.Equal("1.1840 V", viewModel.HeavyVcoreText);
        Assert.Equal("74.6 °C", viewModel.HeavyTemperatureText);
        Assert.Equal("Tctl/Tdie", viewModel.HeavyTemperatureSourceText);
        Assert.True(viewModel.CanEdit);
        Assert.True(viewModel.CanEditFmax);
        Assert.False(viewModel.CanApplyFmax);
        viewModel.AdjustFmax(-1);
        Assert.Equal(5225, viewModel.FmaxMhz);
        viewModel.AdjustFmax(1);
        Assert.Equal(5250, viewModel.FmaxMhz);
        viewModel.FmaxMhz = 5233;
        viewModel.AdjustFmax(-1);
        Assert.Equal(5225, viewModel.FmaxMhz);
        viewModel.AdjustFmax(1);
        Assert.Equal(5250, viewModel.FmaxMhz);
        Assert.Equal(
            "本负载为轻负载，用于 CO 调试。本负载稳定不代表系统稳定，不稳定的参数可能导致系统蓝屏或死机。",
            new Localizer(UiLanguage.ZhCn)["application_load_warning"]);
    }

    public void ResultApplicationScreenshotCommandsMapToFiniteSafeFixtures()
    {
        var common = new Dictionary<string, ResultApplicationScreenshotFixture>
        {
            ["--screenshot-result-application-single-idle"] = new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.Idle),
            ["--screenshot-result-application-dual-idle"] = new(
                ResultApplicationScreenshotTopology.DualCcd9950X,
                ResultApplicationScreenshotState.Idle),
            ["--screenshot-result-application-single-light"] = new(
                ResultApplicationScreenshotTopology.SingleCcd9800X3D,
                ResultApplicationScreenshotState.LightRunning),
        };
        common["--screenshot-result-application-single-heavy-warming"] = new(
            ResultApplicationScreenshotTopology.SingleCcd9800X3D,
            ResultApplicationScreenshotState.HeavyWarming);
        common["--screenshot-result-application-dual-heavy-steady"] = new(
            ResultApplicationScreenshotTopology.DualCcd9950X,
            ResultApplicationScreenshotState.HeavySteady);
        common["--screenshot-result-application-single-heavy-stopped"] = new(
            ResultApplicationScreenshotTopology.SingleCcd9800X3D,
            ResultApplicationScreenshotState.HeavyStopped);
        common["--screenshot-result-application-single-heavy-error"] = new(
            ResultApplicationScreenshotTopology.SingleCcd9800X3D,
            ResultApplicationScreenshotState.HeavyError);
        common["--screenshot-result-application-single-heavy-verified-reset"] = new(
            ResultApplicationScreenshotTopology.SingleCcd9800X3D,
            ResultApplicationScreenshotState.HeavyVerifiedReset);

        foreach (var (option, expected) in common)
        {
            Assert.True(global::CurveAlign.App.App
                .TryParseResultApplicationScreenshotFixture(option, out var actual));
            Assert.Equal(expected, actual);
            var request = global::CurveAlign.App.App.ParseScreenshotRequest(
                [option, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png")]);
            Assert.True(request.IsValid);
        }

        Assert.False(global::CurveAlign.App.App
            .TryParseResultApplicationScreenshotFixture(
                "--screenshot-result-application-arbitrary",
                out _));
        Assert.False(global::CurveAlign.App.App.ParseScreenshotRequest(
            ["--screenshot-result-application-arbitrary", "capture.png"]).IsPresent);
    }

    public async Task CloudResultRefreshSelectsAReplacementAndClearsAnEmptyEditor()
    {
        await using var host = CreateViewModel(isScreenshotMode: true);
        host.PrepareResultApplicationForScreenshot();
        await using var viewModel = new ResultApplicationViewModel(host);
        viewModel.PrepareForScreenshot();
        var template = Assert.Single(viewModel.Candidates).Candidate;
        var first = template with
        {
            Id = "cloud:first",
            CloudConfigurationId = Guid.NewGuid(),
            ConfigurationName = "First",
        };
        var replacement = template with
        {
            Id = "cloud:replacement",
            CloudConfigurationId = Guid.NewGuid(),
            ConfigurationName = "Replacement",
        };

        viewModel.ReplaceCloudCandidates([first, replacement]);
        Assert.Equal(first.CloudConfigurationId,
            viewModel.SelectedCandidate?.Candidate.CloudConfigurationId);

        viewModel.ReplaceCloudCandidates([replacement]);
        Assert.Equal(replacement.CloudConfigurationId,
            viewModel.SelectedCandidate?.Candidate.CloudConfigurationId);
        Assert.False(viewModel.CanDeleteCloudConfiguration);

        viewModel.ReplaceCloudCandidates([]);
        Assert.Null(viewModel.SelectedCandidate);
        Assert.Empty(viewModel.Candidates);
        Assert.Empty(viewModel.Ccd0Rows);
        Assert.Empty(viewModel.Ccd1Rows);
        Assert.False(viewModel.CanDeleteCloudConfiguration);
        Assert.True(viewModel.CanEditFmax);
        Assert.False(viewModel.CanApplyFmax);
        Assert.Equal(viewModel.L["application_no_results"], viewModel.SourceSummary);
    }

    public async Task SiliconQualityPreviewReportsAllThreeCurvesReady()
    {
        await using var host = CreateViewModel(isScreenshotMode: true);
        await host.InitializeAsync();
        using var viewModel = new SiliconQualityCurveViewModel(host);

        await viewModel.InitializeAsync();

        Assert.NotNull(viewModel.Data);
        Assert.Equal(
            viewModel.L["silicon_quality_ready"],
            viewModel.StatusText);
    }

    public void LegacyAutomaticVoltageLimitNamesNormalizeOnlyForDisplay(
        string legacyName,
        string expected)
    {
        Assert.Equal(
            expected,
            ResultApplicationViewModel.NormalizeLegacyCloudConfigurationName(
                legacyName));
    }

    public void CustomOrCurrentCloudNamesAreNeverRewritten(string name)
    {
        Assert.Equal(
            name,
            ResultApplicationViewModel.NormalizeLegacyCloudConfigurationName(
                name));
    }

    public async Task CompletedResultsHideStatusAndKeepProfileValues()
    {
        await using var viewModel = CreateViewModel(isScreenshotMode: true);
        foreach (var core in Enumerable.Range(0, 8))
            viewModel.CoreRows.Add(Row(core));

        viewModel.PrepareCompletedStateForScreenshot();

        Assert.False(viewModel.ResultStatusVisible);
        Assert.Equal(3, viewModel.ProfileHeaders.Count);
        Assert.All(
            viewModel.CoreRows,
            row => Assert.Equal(3, row.Profiles.Count));
    }

    public async Task ScreenshotPreviewStateIsUnavailableOutsideScreenshotMode()
    {
        await using var viewModel = CreateViewModel();
        await using var resultViewModel = new ResultApplicationViewModel(viewModel);

        Assert.Throws<InvalidOperationException>(() =>
            viewModel.PrepareDualCcdForScreenshot(0));
        Assert.Throws<InvalidOperationException>(() =>
            viewModel.PrepareResultApplicationForScreenshot());
        Assert.Throws<InvalidOperationException>(() =>
            viewModel.PrepareLiveStateForScreenshot());
        Assert.Throws<InvalidOperationException>(() =>
            viewModel.PrepareCompletedStateForScreenshot());
        Assert.Throws<InvalidOperationException>(() =>
            resultViewModel.PrepareForScreenshot());
    }

    public async Task DualCcdVoltageProfileColumnsFollowTheSelectedCcd()
    {
        await using var viewModel = CreateViewModel(isScreenshotMode: true);
        viewModel.PrepareDualCcdForScreenshot(0);
        var ccd0Profile = new VoltageProfileResult(
            1.20,
            false,
            [new VoltageProfileCoreResult(
                0,
                -6,
                1.20,
                1.20,
                0,
                MatchStatus.Matched,
                [])],
            DateTimeOffset.UnixEpoch)
        {
            CcdId = 0,
        };
        var ccd1Profile = new VoltageProfileResult(
            1.18,
            false,
            [new VoltageProfileCoreResult(
                8,
                -11,
                1.18,
                1.18,
                0,
                MatchStatus.Matched,
                [])],
            DateTimeOffset.UnixEpoch)
        {
            CcdId = 1,
        };

        viewModel.ApplyEngineEvent(Event(
            "voltage_profile_completed",
            ("ccd_id", 0),
            ("profile", ccd0Profile)));
        Assert.Equal(["1.2000V"], viewModel.ProfileHeaders);

        viewModel.ApplyEngineEvent(Event(
            "voltage_profile_completed",
            ("ccd_id", 1),
            ("profile", ccd1Profile)));
        Assert.Equal(1, viewModel.SelectedCcdId);
        Assert.Equal(["1.1800V"], viewModel.ProfileHeaders);

        viewModel.SelectCcd(0);
        Assert.Equal(["1.2000V"], viewModel.ProfileHeaders);
        Assert.Equal("-6", viewModel.VisibleCoreRows.Single(row => row.CoreId == 0)
            .Profiles["1.2000V"]);
    }

    private static CoreResultRow Row(int core)
    {
        var row = new CoreResultRow
        {
            CoreId = core,
            Rank = core + 1,
            Status = "waiting",
        };
        row.SetBaseType("pending");
        return row;
    }

    private sealed class RecordingInteraction(bool confirm) : IUserInteraction
    {
        public int ConfirmationCount { get; private set; }
        public string LastConfirmationMessage { get; private set; } = "";

        public Task<bool> ConfirmAsync(string message, string title)
        {
            ConfirmationCount++;
            LastConfirmationMessage = message;
            return Task.FromResult(confirm);
        }

        public Task<bool> RequirePhraseAsync(string prompt, string phrase, string title) =>
            Task.FromResult(false);

        public Task ShowInformationAsync(string message, string title) =>
            Task.CompletedTask;

        public Task ShowErrorAsync(string message, string title) =>
            Task.CompletedTask;

        public void OpenFolder(string path)
        {
        }
    }
```
