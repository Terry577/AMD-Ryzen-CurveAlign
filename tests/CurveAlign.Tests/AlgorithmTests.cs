using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Mock;
using CurveAlign.Infrastructure.Ranking;

namespace CurveAlign.Tests;

public sealed class AlgorithmTests
{
    [Fact]
    public void SensorSelectionUsesSavedChoiceBeforeAutomaticDefault()
    {
        var sensors = Sensors();
        Assert.Equal(
            "chipset",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "/lpc/0",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionAcceptsLegacyHardwareNameIdentity()
    {
        var sensors = Sensors();
        Assert.Equal(
            "chipset",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "Nuvoton",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionRejectsSavedIdentityFromDifferentHardware()
    {
        var sensors = Sensors();
        Assert.Equal(
            "vcore",
            SensorSelection.SelectPreferred(
                sensors,
                "chipset",
                "/different/0",
                "Chipset")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDefaultsToVcore()
    {
        var sensors = Sensors();
        Assert.Equal("vcore", SensorSelection.SelectPreferred(sensors, "")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDoesNotGuessWhenVcoreIsUnavailable()
    {
        var sensors = Sensors().Where(sensor => sensor.SensorId != "vcore").ToArray();
        Assert.Null(SensorSelection.SelectPreferred(sensors, ""));
    }

    [Fact]
    public void SensorSelectionPrefersUsableCpuVcore()
    {
        var sensors = new[]
        {
            new VoltageSensor("board", "Board", "Vcore", "Voltage", 1.2, "test")
            {
                HardwareId = "/board/0",
                HardwareType = "Motherboard",
            },
            new VoltageSensor("cpu", "CPU", "CPU Vcore", "Voltage", 1.21, "test")
            {
                HardwareId = "/cpu/0",
                HardwareType = "Cpu",
            },
        };

        Assert.Equal("cpu", SensorSelection.SelectPreferred(sensors, "")?.SensorId);
    }

    [Fact]
    public void SensorSelectionDoesNotAutoSelectUnavailableVcore()
    {
        var sensors = new[]
        {
            new VoltageSensor("vcore", "CPU", "Vcore", "Voltage", null, "test")
            {
                HardwareId = "/cpu/0",
                HardwareType = "Cpu",
            },
        };

        Assert.Null(SensorSelection.SelectPreferred(sensors, ""));
        Assert.Null(SensorSelection.SelectPreferred(
            sensors,
            "vcore",
            "/cpu/0",
            "Vcore"));
    }

    [Theory]
    [InlineData(-50)]
    [InlineData(-1)]
    [InlineData(0)]
    public void CoOffsetsAcceptProductBoundary(int value) =>
        Assert.Equal(value, Limits.ValidateCoOffset(value));

    [Theory]
    [InlineData(-51)]
    [InlineData(1)]
    public void CoOffsetsRejectOutsideProductBoundary(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Limits.ValidateCoOffset(value));

    [Fact]
    public void CandidateOffsetsDescendToConfiguredFloor() =>
        Assert.Equal([0, -1, -2, -3], Limits.CandidateOffsets(-3));

    [Fact]
    public void NearestCandidateBreaksTieTowardZero()
    {
        var stats = Statistics();
        var first = Measurement(-3, 1.21, 1.20, stats);
        var second = Measurement(-4, 1.19, 1.20, stats);
        Assert.Equal(-3, Matching.SelectNearest(first, second).Offset);
    }

    [Fact]
    public void VoltageTargetsFollowFiftyThenTwentyMillivoltGrid()
    {
        Assert.Equal(1.20, VoltageProfiles.NextLowerTarget(1.2216), 4);
        Assert.Equal(1.15, VoltageProfiles.NextLowerTarget(1.20), 4);
        Assert.Equal(1.18, VoltageProfiles.FollowingTarget(1.20), 4);
    }

    [Fact]
    public void SamplingUsesTenPercentTrimmedMean()
    {
        var samples = Enumerable.Range(0, 20)
            .Select(index => new VoltageSample(
                1_000_000L * (index + 1),
                DateTimeOffset.UnixEpoch.AddMilliseconds(index),
                index is 0 ? 0.5 : index is 19 ? 2.0 : 1.2,
                "sensor",
                "test"))
            .ToArray();
        var result = Sampling.Calculate(samples);
        Assert.Equal(1.2, result.TrimmedMeanV, 6);
    }

    [Fact]
    public async Task MockBackendRejectsIncompleteCoreLayout()
    {
        var backend = new MockCurveOptimizerBackend(Topology(4));
        await Assert.ThrowsAsync<BackendException>(
            () => backend.SetOffsetsAsync(
                new Dictionary<int, int> { [0] = 0, [1] = -1 },
                CancellationToken.None));
    }

    [Fact]
    public async Task MockSessionCompletesAndRestoresCoAndFmax()
    {
        var topology = Topology(4);
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var targets = new Dictionary<int, int>
        {
            [0] = -1,
            [1] = -4,
            [2] = -7,
            [3] = -10,
        };
        var provider = new MockVoltageProvider(backend, workload, targets);
        var engine = new AlignmentEngine(
            backend,
            provider,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1, 2, 3]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 4, 8, true),
            new AlgorithmSettings
            {
                MinimumOffset = -15,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            backend,
            5250,
            (_, _) => Task.CompletedTask);

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal("completed", result.Status);
        Assert.True(result.RestoredToZero);
        Assert.True(result.RestoredFmax);
        Assert.Equal(4, result.Results.Count);
        Assert.All(
            await backend.GetOffsetsAsync(CancellationToken.None),
            pair => Assert.Equal(0, pair.Value));
        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task CancellationStillRestoresAllCoreOffsets()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var provider = new MockVoltageProvider(
            backend,
            workload,
            new Dictionary<int, int> { [0] = -2, [1] = -4 });
        using var cancellation = new CancellationTokenSource();
        var engine = new AlignmentEngine(
            backend,
            provider,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            new AlgorithmSettings
            {
                MinimumOffset = -5,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "candidate_started")
                cancellation.Cancel();
        };

        var result = await engine.RunAsync("mock/core-voltage", cancellation.Token);

        Assert.Equal("cancelled", result.Status);
        Assert.True(result.RestoredToZero);
        Assert.All(
            await backend.GetOffsetsAsync(CancellationToken.None),
            pair => Assert.Equal(0, pair.Value));
    }

    [Fact]
    public async Task TwelveCoreMockSessionUsesDynamicTopology()
    {
        const int coreCount = 12;
        var topology = Topology(coreCount);
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var ranking = Enumerable.Range(0, coreCount).Reverse().ToArray();
        var targets = ranking.Select((core, index) => new
        {
            Core = core,
            Offset = -Math.Min(index * 2, 20),
        }).ToDictionary(item => item.Core, item => item.Offset);
        var engine = new AlignmentEngine(
            backend,
            new MockVoltageProvider(backend, workload, targets),
            workload,
            new ManualCoreRankingProvider(topology, ranking),
            new CpuInfo("AuthenticAMD", "12-core mock", coreCount, coreCount * 2, true),
            new AlgorithmSettings
            {
                MinimumOffset = -20,
                MinimumValidSamples = 2,
                SampleWindow = TimeSpan.FromMilliseconds(1),
                SettleTime = TimeSpan.Zero,
            },
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);

        var result = await engine.RunAsync("mock/core-voltage", CancellationToken.None);

        Assert.Equal(coreCount, result.Results.Count);
        Assert.Equal(ranking, result.CoreRanking);
        Assert.True(result.RestoredToZero);
    }

    [Fact]
    public async Task SensorFailureStillRestoresAllCoreOffsets()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology);
        var workload = new MockWorkloadController(topology);
        var engine = CreateFailureEngine(
            topology,
            backend,
            new FailingVoltageProvider(),
            workload);

        await Assert.ThrowsAsync<SensorException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.All(
            await backend.GetOffsetsAsync(CancellationToken.None),
            pair => Assert.Equal(0, pair.Value));
    }

    [Fact]
    public async Task ExhaustedCandidateWriteRetriesStillRestoreAllCores()
    {
        var topology = Topology(2);
        var inner = new MockCurveOptimizerBackend(topology);
        var backend = new FailFirstTwoWritesBackend(inner);
        var workload = new MockWorkloadController(topology);
        var engine = CreateFailureEngine(
            topology,
            backend,
            new FailingVoltageProvider(),
            workload);

        await Assert.ThrowsAsync<BackendException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.All(
            await inner.GetOffsetsAsync(CancellationToken.None),
            pair => Assert.Equal(0, pair.Value));
        Assert.True(backend.WriteCount >= 3);
    }

    [Fact]
    public async Task FailedFmaxApplicationStillRestoresSavedFmaxAndCo()
    {
        var topology = Topology(2);
        var backend = new MockCurveOptimizerBackend(topology)
        {
            FailOnFmaxWriteNumber = 1,
        };
        var workload = new MockWorkloadController(topology);
        var engine = new AlignmentEngine(
            backend,
            new FailingVoltageProvider(),
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            FailureAlgorithmSettings(),
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            backend,
            5250,
            (_, _) => Task.CompletedTask);

        await Assert.ThrowsAsync<BackendException>(
            () => engine.RunAsync("broken", CancellationToken.None));

        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
        Assert.All(
            await backend.GetOffsetsAsync(CancellationToken.None),
            pair => Assert.Equal(0, pair.Value));
    }

    private static CoreTopology Topology(int cores) =>
        CoreTopology.Create(Enumerable.Range(0, cores).ToDictionary(
            id => id,
            id => (IEnumerable<int>)[id, id + cores]));

    private static AlignmentEngine CreateFailureEngine(
        CoreTopology topology,
        ICurveOptimizerBackend backend,
        IVoltageProvider voltage,
        IWorkloadController workload) =>
        new(
            backend,
            voltage,
            workload,
            new ManualCoreRankingProvider(topology, [0, 1]),
            new CpuInfo("AuthenticAMD", "Mock CPU", 2, 4, true),
            FailureAlgorithmSettings(),
            new SamplingSettings { TargetInterval = TimeSpan.FromMilliseconds(1) },
            settleOverride: (_, _) => Task.CompletedTask);

    private static AlgorithmSettings FailureAlgorithmSettings() => new()
    {
        MinimumOffset = -5,
        MinimumValidSamples = 2,
        SampleWindow = TimeSpan.FromMilliseconds(1),
        SettleTime = TimeSpan.Zero,
    };

    private static VoltageSensor[] Sensors() =>
    [
        new("+12v", "Nuvoton", "+12V", "Voltage", 11.976, "test")
        {
            HardwareId = "/lpc/0",
        },
        new("vcore", "Nuvoton", "Vcore", "Voltage", 1.212, "test")
        {
            HardwareId = "/lpc/0",
        },
        new("chipset", "Nuvoton", "Chipset", "Voltage", 0.402, "test")
        {
            HardwareId = "/lpc/0",
        },
    ];

    private static VoltageStatistics Statistics() =>
        new(2, 1.2, 1.2, 1.2, 1.2, 1.2, 0, 1, 1);

    private static CandidateMeasurement Measurement(
        int offset,
        double voltage,
        double reference,
        VoltageStatistics statistics) =>
        new(
            0,
            offset,
            voltage,
            reference,
            Math.Abs(voltage - reference),
            statistics,
            DateTimeOffset.UnixEpoch,
            []);

    private sealed class FailingVoltageProvider : IVoltageProvider
    {
        public Task InitializeAsync(CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VoltageSensor>>([]);

        public Task SelectSensorAsync(
            string sensorId,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<VoltageSample> ReadVoltageAsync(CancellationToken cancellationToken) =>
            Task.FromException<VoltageSample>(
                new SensorException("Injected sensor failure."));

        public Task<long> PrepareMeasurementWindowAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FailFirstTwoWritesBackend(
        MockCurveOptimizerBackend inner) : ICurveOptimizerBackend
    {
        public int WriteCount { get; private set; }

        public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
            CancellationToken cancellationToken) =>
            inner.GetOffsetsAsync(cancellationToken);

        public Task SetOffsetsAsync(
            IReadOnlyDictionary<int, int> offsets,
            CancellationToken cancellationToken)
        {
            WriteCount++;
            return WriteCount <= 2
                ? Task.FromException(new BackendException("Injected write failure."))
                : inner.SetOffsetsAsync(offsets, cancellationToken);
        }

        public Task VerifyOffsetsAsync(
            IReadOnlyDictionary<int, int> expected,
            CancellationToken cancellationToken) =>
            inner.VerifyOffsetsAsync(expected, cancellationToken);

        public Task<CoreTopology> GetEnabledCoreMappingAsync(
            CancellationToken cancellationToken) =>
            inner.GetEnabledCoreMappingAsync(cancellationToken);
    }
}
