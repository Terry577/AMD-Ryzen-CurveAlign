# `tests/CurveAlign.Tests/UiPresentationTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task VoltageSamplesUpdateTheActiveTableRowImmediately()
    {
        await using var viewModel = new MainViewModel(new SilentInteraction());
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
        await using var viewModel = new MainViewModel(new SilentInteraction());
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

    public async Task SuccessfulRestoreResetsEveryDisplayedCurrentCo()
    {
        await using var viewModel = new MainViewModel(new SilentInteraction());
        foreach (var core in Enumerable.Range(0, 4))
        {
            var row = Row(core);
            row.CurrentCo = core == 1 ? 0 : -40;
            viewModel.CoreRows.Add(row);
        }

        viewModel.ApplyEngineEvent(Event("restore_completed", ("success", true)));

        Assert.All(viewModel.CoreRows, row => Assert.Equal(0, row.CurrentCo));
        Assert.Equal("0", viewModel.CurrentCoText);
    }

    public async Task ResultApplicationDisplaysTheRecordedFmax()
    {
        await using var host = new MainViewModel(new SilentInteraction());
        host.PrepareResultApplicationForScreenshot();
        await using var viewModel = new ResultApplicationViewModel(host);

        viewModel.PrepareForScreenshot();

        Assert.Contains(
            "FMax 5250 MHz",
            Assert.Single(viewModel.Candidates).DisplayName,
            StringComparison.Ordinal);
        Assert.True(viewModel.IsLoadRunning);
        Assert.True(viewModel.CanEdit);
        Assert.Equal("1.0960 V", viewModel.LiveVoltageText);
        Assert.Equal(
            "CPU Core Voltage (SVI3 TFN)",
            viewModel.LiveSensorText);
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

    public async Task CompletedResultsHideStatusAndKeepProfileValues()
    {
        await using var viewModel = new MainViewModel(new SilentInteraction());
        foreach (var core in Enumerable.Range(0, 8))
            viewModel.CoreRows.Add(Row(core));

        viewModel.PrepareCompletedStateForScreenshot();

        Assert.False(viewModel.ResultStatusVisible);
        Assert.Equal(3, viewModel.ProfileHeaders.Count);
        Assert.All(
            viewModel.CoreRows,
            row => Assert.Equal(3, row.Profiles.Count));
    }

    public async Task DualCcdViewSwitchesWithEngineEventsAndKeepsCcd1Normal()
    {
        await using var viewModel = new MainViewModel(new SilentInteraction());
        viewModel.PrepareDualCcdForScreenshot(0);

        Assert.True(viewModel.Ccd1Available);
        Assert.Equal(8, viewModel.VisibleCoreRows.Count);
        Assert.Contains(
            viewModel.VisibleCoreRows,
            row => row.BaseType == viewModel.L["gold_core"]);
        Assert.Contains(
            viewModel.VisibleCoreRows,
            row => row.BaseType == viewModel.L["silver_core"]);

        viewModel.ApplyEngineEvent(Event(
            "baseline_completed",
            ("ccd_id", 1),
            ("core_id", 8),
            ("voltage_v", 1.2150),
            ("scanned_cores", 9),
            ("total_cores", 16)));

        Assert.Equal(1, viewModel.SelectedCcdId);
        Assert.Equal(Enumerable.Range(8, 8), viewModel.VisibleCoreRows.Select(row => row.CoreId));
        Assert.All(
            viewModel.VisibleCoreRows,
            row => Assert.Equal(viewModel.L["normal"], row.BaseType));
    }

    public async Task DualCcdVoltageProfileColumnsFollowTheSelectedCcd()
    {
        await using var viewModel = new MainViewModel(new SilentInteraction());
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
```
