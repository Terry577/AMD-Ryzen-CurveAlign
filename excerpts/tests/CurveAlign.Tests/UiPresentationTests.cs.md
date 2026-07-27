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
