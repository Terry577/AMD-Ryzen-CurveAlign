# `tests/CurveAlign.Tests/CloudTelemetryTests.cs`

技术片段，保留原文件内的顺序。 / Selected excerpts in source order.

```csharp
    public void CommonPayloadPreservesPerCcdZeroBaselineAndRawSamples()
    {
        var result = CreateCompletedSession();

        var payload = TelemetryPayloadMapper.Create(
            result,
            new string('a', 64),
            CreateCaptureContext());

        Assert.True(payload.IsRealHardware);
        Assert.True(payload.RestoredHardwareState);
        Assert.Equal([0, 1], payload.Measurements
            .Where(item => item.Stage == "baseline_zero")
            .Select(item => item.CcdIndex)
            .Order());
        var ccdZero = Assert.Single(
            payload.Measurements,
            item => item.Stage == "baseline_zero" && item.CcdIndex == 0);
        Assert.True(ccdZero.IsSelected);
        Assert.False(ccdZero.CarriedForward);
        Assert.Equal(0, ccdZero.CoValue);
        Assert.Equal(1_211_150, ccdZero.RepresentativeMicrovolts);
        Assert.Equal(
            [1_211_100, 1_211_200],
            ccdZero.SamplesMicrovolts);
        var rankingBaselines = payload.Measurements
            .Where(item => item.Stage == "ranking_baseline")
            .OrderBy(item => item.CoreIndex)
            .ToArray();
        Assert.Equal(4, rankingBaselines.Length);
        Assert.Equal([0, 1, 2, 3], rankingBaselines.Select(
            item => item.CoreIndex));
        Assert.All(rankingBaselines, item =>
        {
            Assert.Equal(0, item.CoValue);
            Assert.True(item.IsSelected);
            Assert.NotEmpty(item.SamplesMicrovolts);
        });

        Assert.Equal(
            Enumerable.Range(0, payload.Measurements.Count),
            payload.Measurements.Select(item => item.SequenceNumber));
        foreach (var core in result.Results)
        {
            var measurements = payload.Measurements
                .Where(item =>
                    item.CoreIndex == core.PhysicalCoreId &&
                    item.Stage is "alignment_candidate" or "alignment_final")
                .ToArray();
            var selected = Assert.Single(measurements, item => item.IsSelected);
            Assert.Equal("alignment_final", selected.Stage);
            Assert.Equal(core.CalculatedOffset, selected.CoValue);
            Assert.All(
                measurements.Where(item => !item.IsSelected),
                item => Assert.Equal("alignment_candidate", item.Stage));
            Assert.All(
                measurements,
                item => Assert.NotEmpty(item.SamplesMicrovolts));
        }
    }

    public void ReusedReferenceBaselineIsNotUploadedTwice()
    {
        var result = CreateCompletedSession();
        var rankingBaseline = Assert.Single(
            result.RankingBaselines,
            item => item.PhysicalCoreId == 0);
        var reusedMeasurement = rankingBaseline.Measurement with
        {
            ReferenceVoltageV =
                rankingBaseline.Measurement.RepresentativeVoltageV,
            AbsoluteErrorV = 0,
        };
        var originalCore = Assert.Single(
            result.Results,
            item => item.PhysicalCoreId == 0);
        var reusedCore = originalCore with
        {
            CalculatedOffset = 0,
            MeasuredVoltageV = reusedMeasurement.RepresentativeVoltageV,
            ReferenceVoltageV = reusedMeasurement.RepresentativeVoltageV,
            VoltageDeltaV = 0,
            Measurements = [reusedMeasurement],
        };
        result = result with
        {
            Results = result.Results
                .Select(item => item.PhysicalCoreId == 0 ? reusedCore : item)
                .ToArray(),
            RankingBaselines = result.RankingBaselines
                .Select(item => item.PhysicalCoreId == 0
                    ? item with { Measurement = reusedMeasurement }
                    : item)
                .ToArray(),
        };

        var payload = TelemetryPayloadMapper.Create(
            result,
            new string('e', 64),
            CreateCaptureContext());

        var baseline = Assert.Single(
            payload.Measurements,
            item =>
                item.CoreIndex == 0 &&
                item.Stage == "ranking_baseline");
        var final = Assert.Single(
            payload.Measurements,
            item =>
                item.CoreIndex == 0 &&
                item.Stage == "alignment_final");
        Assert.False(baseline.CarriedForward);
        Assert.NotEmpty(baseline.SamplesMicrovolts);
        Assert.True(final.CarriedForward);
        Assert.Empty(final.SamplesMicrovolts);
        Assert.Equal(
            baseline.RepresentativeMicrovolts,
            final.RepresentativeMicrovolts);
    }

    public void HardwareSnapshotPreservesCcdGroupAndNumaMembership()
    {
        var topology = CreateWindowsTopology();
        var coreTopology = topology.ToCoreTopology();
        var ccdTopology = CoreCcdTopology.Create(
            coreTopology,
            2,
            new Dictionary<int, int>
            {
                [0] = 0,
                [1] = 0,
                [2] = 1,
                [3] = 1,
            });

        var snapshot = TelemetrySnapshotFactory.CreateHardware(
            topology,
            ccdTopology,
            CreateHardwareInfo(),
            true);

        Assert.Equal("AMD Ryzen 9 9950X 16-Core Processor", snapshot.CpuName);
        Assert.Equal("GraniteRidge", snapshot.CpuArchitecture);
        Assert.Equal("B40F40 (GraniteRidge)", snapshot.Cpuid);
        Assert.Equal(2, snapshot.CcdCount);
        Assert.Equal(4, snapshot.PhysicalCoreCount);
        Assert.Equal(8, snapshot.LogicalProcessorCount);
        Assert.True(snapshot.SmtEnabled);
        Assert.Equal([0, 0, 1, 1], snapshot.PhysicalCores
            .Select(core => core.CcdIndex));
        Assert.Equal(
            [(0, 4), (1, 4)],
            snapshot.ProcessorGroups.Select(group =>
                (group.Group, group.ActiveProcessorCount)));
        Assert.Equal([0, 1], snapshot.NumaNodes.Select(node => node.Node));
        Assert.Equal(
            [0, 1, 2, 3],
            snapshot.NumaNodes[0].LogicalProcessorGlobalIndexes);
        Assert.Equal(
            [4, 5, 6, 7],
            snapshot.NumaNodes[1].LogicalProcessorGlobalIndexes);
        Assert.All(
            snapshot.PhysicalCores.Take(2)
                .SelectMany(core => core.LogicalProcessors),
            logical => Assert.Equal(0, logical.NumaNode));
        Assert.All(
            snapshot.PhysicalCores.Skip(2)
                .SelectMany(core => core.LogicalProcessors),
            logical => Assert.Equal(1, logical.NumaNode));
    }

    public async Task OutboxWritesAtomicallyAndRoundTripsThePayload()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        using var store = new TelemetryOutboxStore(_temporaryDirectory);
        var payload = CreatePayload();

        await store.EnqueueAsync(payload, CancellationToken.None);

        var files = Directory.GetFiles(
            _temporaryDirectory,
            "*",
            SearchOption.AllDirectories);
        Assert.Single(files);
        Assert.EndsWith(
            $"{payload.ExternalSessionId:D}.json",
            files[0],
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            files,
            path => path.EndsWith(".tmp", StringComparison.Ordinal));
        var loaded = Assert.Single(
            await store.LoadPendingAsync(CancellationToken.None));
        Assert.Equal(payload.ExternalSessionId, loaded.Payload.ExternalSessionId);
        Assert.Equal(
            payload.Measurements.Select(item => item.SamplesMicrovolts),
            loaded.Payload.Measurements.Select(item => item.SamplesMicrovolts));
    }

    private static CandidateMeasurement Measurement(
        int core,
        int offset,
        double representative,
        double reference,
        int secondOffset,
        params double[] rawValues)
    {
        if (rawValues.Length == 0)
            rawValues = [representative - 0.00005, representative + 0.00005];
        var samples = rawValues
            .Select((voltage, index) => new VoltageSample(
                index,
                SessionStart.AddSeconds(secondOffset).AddMilliseconds(index * 150),
                voltage,
                "sensor-1",
                "test"))
            .ToArray();
        var statistics = new VoltageStatistics(
            samples.Length,
            rawValues.Min(),
            rawValues.Max(),
            rawValues.Average(),
            representative,
            representative,
            0.00001,
            150,
            150);
        return new CandidateMeasurement(
            core,
            offset,
            representative,
            reference,
            Math.Abs(representative - reference),
            statistics,
            samples[^1].WallTimeUtc,
            samples);
    }

    private static WindowsTopologySnapshot CreateWindowsTopology()
    {
        var cores = Enumerable.Range(0, 4)
            .Select(core =>
            {
                var group = (ushort)(core / 2);
                var firstGlobal = core * 2;
                return new PhysicalCoreInfo(
                    core,
                    [
                        new LogicalProcessorLocation(
                            firstGlobal,
                            group,
                            (byte)(firstGlobal % 4)),
                        new LogicalProcessorLocation(
                            firstGlobal + 1,
                            group,
                            (byte)((firstGlobal + 1) % 4)),
                    ],
                    0,
                    true);
            })
            .ToArray();
        return new WindowsTopologySnapshot([4, 4], cores)
        {
            NumaNodes = [0, 1],
            NumaNodeMappings =
            [
                new NumaNodeInfo(
                    0,
                    cores.Take(2)
                        .SelectMany(core => core.LogicalProcessors)
                        .ToArray()),
                new NumaNodeInfo(
                    1,
                    cores.Skip(2)
                        .SelectMany(core => core.LogicalProcessors)
                        .ToArray()),
            ],
        };
    }

    private sealed class RecordingHandler(
        HttpStatusCode statusCode,
        string? responseJson = null)
        : HttpMessageHandler
    {
        public byte[] Body { get; private set; } = [];
        public IReadOnlyList<string> ContentEncodings { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            ContentEncodings = request.Content.Headers.ContentEncoding.ToArray();
            return new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(
                    responseJson ?? "{}",
                    System.Text.Encoding.UTF8,
                    "application/json"),
            };
        }
    }
```
