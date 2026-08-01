using System.Text.Json;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Mock;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Ranking;

namespace CurveAlign.Tests;

public sealed class StandardFmaxEngineTests
{
    [Fact]
    public async Task CompletedRunUsesUserTargetButRestoresCatalogStandard()
    {
        var (engine, backend) = CreateEngine();
        var events = new List<AlignmentEvent>();
        engine.EventEmitted += (_, message) => events.Add(message);

        var result = await engine.RunAsync(
            "mock/core-voltage",
            CancellationToken.None);

        Assert.Equal("completed", result.Status);
        Assert.Equal(5500, result.PreRunFmaxMhz);
        Assert.Equal(5250, result.TestFmaxMhz);
        Assert.Equal(5225, result.RestoreTargetFmaxMhz);
        Assert.Equal(5225, result.RestoredFmaxMhz);
        Assert.Equal(StandardFmaxPolicy.CatalogStandardSource, result.FmaxRestoreSource);
        Assert.True(result.RestoredFmax);
        Assert.False(result.RestoredOriginalFmax);
        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));

        var reportJson = JsonSerializer.Serialize(
            ReportWriter.SessionPayload(result));
        using var report = JsonDocument.Parse(reportJson);
        var session = report.RootElement.GetProperty("Session");
        Assert.Equal(5500, session.GetProperty("PreRunFmaxMhz").GetInt32());
        Assert.Equal(5225, session.GetProperty("RestoreTargetFmaxMhz").GetInt32());
        Assert.Equal(5225, session.GetProperty("RestoredFmaxMhz").GetInt32());
        Assert.True(session.GetProperty("RestoredFmaxTarget").GetBoolean());
        Assert.False(session.GetProperty("RestoredOriginalFmax").GetBoolean());

        var saved = Assert.Single(events, item => item.Name == "fmax_saved");
        Assert.Equal(5500, saved.Data["pre_run_fmax_mhz"]);
        Assert.Equal(5225, saved.Data["restore_target_fmax_mhz"]);
        Assert.Equal(
            StandardFmaxPolicy.CatalogStandardSource,
            saved.Data["fmax_restore_source"]);
        var restored = Assert.Single(
            events,
            item => item.Name == "fmax_restore_completed");
        Assert.Equal(5225, restored.Data["restored_actual_fmax_mhz"]);
    }

    [Fact]
    public async Task CancelledRunStillRestoresCatalogStandard()
    {
        var (engine, backend) = CreateEngine();
        using var cancellation = new CancellationTokenSource();
        engine.EventEmitted += (_, message) =>
        {
            if (message.Name == "candidate_started")
                cancellation.Cancel();
        };

        var result = await engine.RunAsync(
            "mock/core-voltage",
            cancellation.Token);

        Assert.Equal("cancelled", result.Status);
        Assert.True(result.RestoredFmax);
        Assert.Equal(5225, result.RestoreTargetFmaxMhz);
        Assert.Equal(5225, result.RestoredFmaxMhz);
        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RecoverableRunFailureStillRestoresCatalogStandard()
    {
        var (engine, backend) = CreateEngine(new FailingVoltageProvider());

        await Assert.ThrowsAsync<SensorException>(() => engine.RunAsync(
            "broken",
            CancellationToken.None));

        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
    }

    [Fact]
    public async Task TransientFirstRestoreReadFailureRetriesAndRestoresCatalogStandard()
    {
        var (engine, backend) = CreateEngine();
        // Reads 1 and 2 capture the pre-run value and verify the test target.
        // Read 3 is the first restore verification and fails once.
        backend.FailOnFmaxReadNumber = 3;

        var result = await engine.RunAsync(
            "mock/core-voltage",
            CancellationToken.None);

        Assert.Equal("completed", result.Status);
        Assert.True(result.RestoredFmax);
        Assert.Equal(5225, result.RestoreTargetFmaxMhz);
        Assert.Equal(5225, result.RestoredFmaxMhz);
        Assert.Equal([5250, 5225, 5225], backend.FmaxWriteHistory);
        Assert.Equal(5225, await backend.GetFmaxAsync(CancellationToken.None));
    }

    private static (AlignmentEngine Engine, MockCurveOptimizerBackend Backend)
        CreateEngine(IVoltageProvider? provider = null)
    {
        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var backend = new MockCurveOptimizerBackend(
            topology,
            initialFmaxMhz: 5500);
        var workload = new MockWorkloadController(topology);
        provider ??= new MockVoltageProvider(
            backend,
            workload,
            new Dictionary<int, int> { [0] = -2, [1] = -4 },
            interval: TimeSpan.FromMilliseconds(1));
        return (
            new AlignmentEngine(
                backend,
                provider,
                workload,
                new ManualCoreRankingProvider(topology, [0, 1]),
                new CpuInfo(
                    "AuthenticAMD",
                    "AMD Ryzen 7 9800X3D 8-Core Processor",
                    2,
                    4,
                    true),
                new AlgorithmSettings
                {
                    MinimumOffset = -5,
                    MinimumValidSamples = 2,
                    SampleWindow = TimeSpan.FromMilliseconds(1),
                    SettleTime = TimeSpan.Zero,
                },
                new SamplingSettings
                {
                    TargetInterval = TimeSpan.FromMilliseconds(1),
                },
                backend,
                targetFmaxMhz: 5250,
                settleOverride: (_, _) => Task.CompletedTask),
            backend);
    }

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

        public Task<VoltageSample> ReadVoltageAsync(
            CancellationToken cancellationToken) =>
            Task.FromException<VoltageSample>(
                new SensorException("Injected sensor failure."));

        public Task<long> PrepareMeasurementWindowAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
