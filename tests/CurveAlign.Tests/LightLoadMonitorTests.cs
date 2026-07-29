using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;

namespace CurveAlign.Tests;

public sealed class LightLoadMonitorTests
{
    [Fact]
    public async Task SessionStreamsVoltageAndStopsBothComponents()
    {
        var workload = new TestWorkloadController();
        var provider = new TestVoltageProvider();
        var received = new TaskCompletionSource<VoltageSample>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        await using var session = new LightLoadMonitorSession(workload, provider);
        session.VoltageUpdated += sample => received.TrySetResult(sample);

        await session.StartAsync("selected-vcore", 0, CancellationToken.None);
        var sample = await received.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(1.1875, sample.VoltageV, 4);
        Assert.True(session.IsRunning);
        Assert.Equal("selected-vcore", provider.SelectedSensorId);

        await session.StopAsync();

        Assert.False(session.IsRunning);
        Assert.True(workload.StopCalled);
        Assert.True(workload.Disposed);
        Assert.True(provider.Disposed);
    }

    [Fact]
    public async Task SensorFailureStopsAndDisposesTheLoad()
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
}
