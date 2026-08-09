# `tests/CurveAlign.Cloud.Tests/SiliconQualityCurveTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public async Task RepositorySelectsWholeBestWorstAndLatestCurrentCurves()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        var currentDevice = Hash("quality-current-device");
        await database.InsertSessionAsync(
            Hash("quality-best-device"),
            1_050_000,
            DateTimeOffset.UtcNow.AddMinutes(-3),
            resultHasCheckpoints: true);
        await database.InsertSessionAsync(
            currentDevice,
            1_350_000,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            resultHasCheckpoints: false,
            includeEvidence: true);
        await database.InsertSessionAsync(
            currentDevice,
            1_200_000,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            resultHasCheckpoints: true);

        var selected = await database.Repository.SelectAsync(
            CpuModel,
            StandardFmaxMhz,
            ccdCount: 1,
            coreCount: 8,
            currentDevice,
            TestContext.Current.CancellationToken);

        AssertCurve(selected.Best, 1_050_000);
        AssertCurve(selected.Worst, 1_350_000);
        AssertCurve(selected.Current, 1_200_000);
    }

    public async Task TwoCcdCurvesUsePerPointMeanAndWholeSessionScore()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        const string model = "AMD Ryzen 9 9950X 16-Core Processor";
        var firstDevice = Hash("quality-two-ccd-first");
        var secondDevice = Hash("quality-two-ccd-second");
        Func<int, int, int> firstVoltages = (index, ccd) => ccd == 0
            ? 1_000_000 + index * 1_000
            : 1_400_000 - index * 500;
        Func<int, int, int> secondVoltages = (index, _) =>
            1_150_000 + index * 100;
        await database.InsertSessionAsync(
            firstDevice,
            0,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            true,
            standardFmaxMhz: 5725,
            cpuModel: model,
            ccdCount: 2,
            coreCount: 16,
            voltageSelector: firstVoltages);
        await database.InsertSessionAsync(
            secondDevice,
            0,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            true,
            standardFmaxMhz: 5725,
            cpuModel: model,
            ccdCount: 2,
            coreCount: 16,
            voltageSelector: secondVoltages);

        var selected = await database.Repository.SelectAsync(
            model,
            5725,
            2,
            16,
            secondDevice,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ExpectedFmaxValues(5725),
            selected.Best?.Points.Select(point => point.FmaxMhz));
        Assert.Equal(
            Enumerable.Range(0, 17).Select(index =>
                secondVoltages(index, 0)),
            selected.Best?.Points.Select(point =>
                point.RepresentativeMicrovolts));
        Assert.Equal(
            Enumerable.Range(0, 17).Select(index => checked((int)Math.Round(
                (firstVoltages(index, 0) + firstVoltages(index, 1)) / 2d,
                MidpointRounding.AwayFromZero))),
            selected.Worst?.Points.Select(point =>
                point.RepresentativeMicrovolts));
        Assert.Equal(selected.Best?.Points, selected.Current?.Points);
    }

    public async Task ScoreTiesUseNewestThenLowestSessionIdDeterministically()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        Func<int, int, int> lowFirst = (index, _) => index switch
        {
            0 => 1_100_000,
            16 => 1_300_000,
            _ => 1_200_000,
        };
        Func<int, int, int> highFirst = (index, _) => index switch
        {
            0 => 1_300_000,
            16 => 1_100_000,
            _ => 1_200_000,
        };

        await database.ResetAsync();
        await database.InsertSessionAsync(
            Hash("quality-tie-old"),
            0,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            true,
            voltageSelector: lowFirst);
        var newestDevice = Hash("quality-tie-new");
        await database.InsertSessionAsync(
            newestDevice,
            0,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            true,
            voltageSelector: highFirst);
        var newest = await database.Repository.SelectAsync(
            CpuModel,
            5225,
            1,
            8,
            newestDevice,
            TestContext.Current.CancellationToken);
        Assert.Equal(1_300_000,
            newest.Best?.Points[0].RepresentativeMicrovolts);
        Assert.Equal(newest.Best?.Points, newest.Worst?.Points);

        await database.ResetAsync();
        var sameTime = DateTimeOffset.UtcNow;
        var lowerId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var higherId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        await database.InsertSessionAsync(
            Hash("quality-tie-low-id"),
            0,
            sameTime,
            true,
            voltageSelector: lowFirst,
            fixedSessionId: lowerId);
        await database.InsertSessionAsync(
            Hash("quality-tie-high-id"),
            0,
            sameTime,
            true,
            voltageSelector: highFirst,
            fixedSessionId: higherId);
        var lower = await database.Repository.SelectAsync(
            CpuModel,
            5225,
            1,
            8,
            Hash("unrelated-current-device"),
            TestContext.Current.CancellationToken);
        Assert.Equal(1_100_000,
            lower.Best?.Points[0].RepresentativeMicrovolts);
        Assert.Equal(lower.Best?.Points, lower.Worst?.Points);
    }

    public async Task ResearchCurvesJoinPopulationButNeverReplaceCurrent()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        var currentDevice = Hash("quality-research-current-device");
        await database.InsertSessionAsync(
            currentDevice,
            1_200_000,
            DateTimeOffset.UtcNow.AddMinutes(-3),
            resultHasCheckpoints: true);
        await database.InsertResearchSubmissionAsync(
            Hash("quality-research-best-device"),
            1_050_000,
            DateTimeOffset.UtcNow.AddMinutes(-2));
        await database.InsertResearchSubmissionAsync(
            currentDevice,
            1_350_000,
            DateTimeOffset.UtcNow.AddMinutes(-1));

        var selected = await database.Repository.SelectAsync(
            CpuModel,
            StandardFmaxMhz,
            1,
            8,
            currentDevice,
            TestContext.Current.CancellationToken);

        AssertCurve(selected.Best, 1_050_000);
        AssertCurve(selected.Worst, 1_350_000);
        AssertCurve(selected.Current, 1_200_000);
    }

    public async Task ResearchTwoCcdCurvesUseMeanAndWholeSubmissionScore()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        const string model = "AMD Ryzen 9 9950X 16-Core Processor";
        Func<int, int, int> crossing = (index, ccd) => ccd == 0
            ? 1_000_000 + index * 1_000
            : 1_400_000 - index * 500;
        Func<int, int, int> lower = (index, _) =>
            1_150_000 + index * 100;
        await database.InsertResearchSubmissionAsync(
            Hash("quality-research-two-ccd-crossing"),
            0,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            standardFmaxMhz: 5725,
            cpuModel: model,
            ccdCount: 2,
            coreCount: 16,
            voltageSelector: crossing);
        await database.InsertResearchSubmissionAsync(
            Hash("quality-research-two-ccd-lower"),
            0,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            standardFmaxMhz: 5725,
            cpuModel: model,
            ccdCount: 2,
            coreCount: 16,
            voltageSelector: lower);

        var selected = await database.Repository.SelectAsync(
            model,
            5725,
            2,
            16,
            Hash("quality-research-two-ccd-current"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            Enumerable.Range(0, 17).Select(index => lower(index, 0)),
            selected.Best?.Points.Select(point =>
                point.RepresentativeMicrovolts));
        Assert.Equal(
            Enumerable.Range(0, 17).Select(index => checked((int)Math.Round(
                (crossing(index, 0) + crossing(index, 1)) / 2d,
                MidpointRounding.AwayFromZero))),
            selected.Worst?.Points.Select(point =>
                point.RepresentativeMicrovolts));
        Assert.Null(selected.Current);
    }

    public async Task CalculationAndResearchTiesChooseOneWholeCurve()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        Func<int, int, int> lowFirst = (index, _) => index switch
        {
            0 => 1_100_000,
            16 => 1_300_000,
            _ => 1_200_000,
        };
        Func<int, int, int> highFirst = (index, _) => index switch
        {
            0 => 1_300_000,
            16 => 1_100_000,
            _ => 1_200_000,
        };
        await database.InsertSessionAsync(
            Hash("quality-cross-source-calculation"),
            0,
            DateTimeOffset.UtcNow.AddMinutes(-2),
            resultHasCheckpoints: true,
            voltageSelector: lowFirst);
        await database.InsertResearchSubmissionAsync(
            Hash("quality-cross-source-research"),
            0,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            voltageSelector: highFirst);

        var selected = await database.Repository.SelectAsync(
            CpuModel,
            StandardFmaxMhz,
            1,
            8,
            Hash("quality-cross-source-current"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            Enumerable.Range(0, 17).Select(index => highFirst(index, 0)),
            selected.Best?.Points.Select(point =>
                point.RepresentativeMicrovolts));
        Assert.Equal(selected.Best?.Points, selected.Worst?.Points);
        Assert.Null(selected.Current);
    }

    public async Task ResearchPopulationRejectsInvalidCurves(
        ResearchDefect defect)
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        const string model = "AMD Ryzen 9 9950X 16-Core Processor";
        await database.InsertResearchSubmissionAsync(
            Hash($"quality-research-invalid:{defect}"),
            1_150_000,
            DateTimeOffset.UtcNow,
            defect,
            standardFmaxMhz: 5725,
            cpuModel: model,
            ccdCount: 2,
            coreCount: 16);

        var selected = await database.Repository.SelectAsync(
            model,
            5725,
            2,
            16,
            Hash("quality-research-unrelated-current"),
            TestContext.Current.CancellationToken);

        Assert.Null(selected.Best);
        Assert.Null(selected.Worst);
        Assert.Null(selected.Current);
    }

    public async Task ResearchCatalogOverrideRejectsOldAxisAndAcceptsNewAxis()
    {
        await using var database = await CurveDatabase.OpenAsync();
        if (!database.Available)
            return;
        await database.ResetAsync();
        await database.InsertResearchSubmissionAsync(
            Hash("quality-research-old-axis"),
            1_100_000,
            DateTimeOffset.UtcNow.AddMinutes(-2));

        var oldAxis = await database.Repository.SelectAsync(
            CpuModel,
            5250,
            1,
            8,
            Hash("quality-research-current"),
            TestContext.Current.CancellationToken);
        Assert.Null(oldAxis.Best);

        await database.InsertResearchSubmissionAsync(
            Hash("quality-research-new-axis"),
            1_250_000,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            standardFmaxMhz: 5250);
        var newAxis = await database.Repository.SelectAsync(
            CpuModel,
            5250,
            1,
            8,
            Hash("quality-research-current"),
            TestContext.Current.CancellationToken);

        AssertCurve(newAxis.Best, 1_250_000, 5250);
        AssertCurve(newAxis.Worst, 1_250_000, 5250);
        Assert.Null(newAxis.Current);
    }

    private static void AssertCurve(
        SiliconQualityCurveSeries? curve,
        int baseMicrovolts,
        int standardFmaxMhz = StandardFmaxMhz)
    {
        Assert.NotNull(curve);
        Assert.Equal(17, curve.Points.Count);
        Assert.Equal(ExpectedFmaxValues(standardFmaxMhz), curve.Points.Select(
            point => point.FmaxMhz));
        Assert.Equal(baseMicrovolts, curve.Points[0].RepresentativeMicrovolts);
        Assert.Equal(
            baseMicrovolts + 16 * 100,
            curve.Points[^1].RepresentativeMicrovolts);
    }
```
