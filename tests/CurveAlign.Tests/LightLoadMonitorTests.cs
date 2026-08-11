using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.Tests;

public sealed class LightLoadMonitorTests
{
    [Fact]
    public async Task LightAndHeavyTelemetryFailuresStopAndDisposeTheirLoads()
    {
        var workload = new TestWorkloadController();
        var provider = new TestVoltageProvider { FailReads = true };
        await using var session = new LightLoadMonitorSession(workload, provider);

        await session.StartAsync("selected-vcore", 0, CancellationToken.None);

        await Assert.ThrowsAsync<SensorException>(
            async () => await session.Completion);
        Assert.False(session.IsRunning);
        Assert.True(workload.StopCalled);
        Assert.True(workload.Disposed);
        Assert.True(provider.Disposed);

        var telemetry = new FakeTelemetryProvider(new HeavyWorkloadTelemetrySample(
            1,
            500,
            DateTimeOffset.UtcNow,
            1.15,
            65,
            "tctl-tdie"));
        var heavyWorkload = new FakeHeavyController();
        await using var heavySession = new HeavyLoadMonitorSession(
            heavyWorkload,
            telemetry,
            new HeavyLoadMonitorOptions
            {
                InitialTelemetryTimeout = TimeSpan.FromSeconds(1),
                TelemetryTimeout = TimeSpan.FromMilliseconds(50),
            });
        await heavySession.StartAsync(CancellationToken.None);

        await Assert.ThrowsAsync<BackendException>(async () =>
            await heavySession.Completion);

        Assert.True(heavyWorkload.StopCalled);
        Assert.True(heavyWorkload.Disposed);
        Assert.True(telemetry.Disposed);
    }

    private sealed class TestWorkloadController : IWorkloadController
    {
        public bool IsRunning { get; private set; }
        public bool StopCalled { get; private set; }
        public bool Disposed { get; private set; }

        public Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            StopCalled = true;
            IsRunning = false;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsRunning = false;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestVoltageProvider : IVoltageProvider
    {
        private int _readCount;

        public bool FailReads { get; init; }
        public bool Disposed { get; private set; }
        public string SelectedSensorId { get; private set; } = "";

        public Task InitializeAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VoltageSensor>>([]);

        public Task SelectSensorAsync(
            string sensorId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SelectedSensorId = sensorId;
            return Task.CompletedTask;
        }

        public async Task<VoltageSample> ReadVoltageAsync(
            CancellationToken cancellationToken)
        {
            if (FailReads)
                throw new SensorException("Injected sensor failure.");
            if (Interlocked.Increment(ref _readCount) != 1)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                throw new InvalidOperationException("Unreachable.");
            }
            return new VoltageSample(
                1,
                DateTimeOffset.UtcNow,
                1.1875,
                SelectedSensorId,
                "test");
        }

        public Task<long> PrepareMeasurementWindowAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0L);

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeTelemetryProvider(
        params HeavyWorkloadTelemetrySample[] samples)
        : IHeavyWorkloadTelemetryProvider
    {
        private readonly Queue<HeavyWorkloadTelemetrySample> _samples =
            new(samples);

        public bool Disposed { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        public async Task<HeavyWorkloadTelemetrySample> ReadAsync(
            CancellationToken cancellationToken)
        {
            if (_samples.TryDequeue(out var sample))
                return sample;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeHeavyController : IHeavyWorkloadController
    {
        private readonly TaskCompletionSource _completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsRunning { get; private set; }
        public Task Completion => _completion.Task;
        public bool StopCalled { get; private set; }
        public bool Disposed { get; private set; }

        public event Action<HeavyWorkloadProgress>? ProgressUpdated;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IsRunning = true;
            ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
                HeavyWorkloadPhase.WarmingUp,
                16,
                4,
                1,
                0,
                0,
                0));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StopCalled = true;
            IsRunning = false;
            ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
                HeavyWorkloadPhase.Stopped,
                16,
                0,
                1,
                1,
                1,
                0));
            _completion.TrySetResult();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsRunning = false;
            _completion.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
