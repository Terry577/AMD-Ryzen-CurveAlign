// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public sealed class LightLoadMonitorSession(
    IWorkloadController workload,
    IVoltageProvider voltageProvider) : IAsyncDisposable
{
    private readonly CancellationTokenSource _stopSource = new();
    private Task? _completion;
    private int _started;

    public event Action<VoltageSample>? VoltageUpdated;

    public Task Completion => _completion ?? Task.CompletedTask;

    public bool IsRunning =>
        Volatile.Read(ref _started) != 0 &&
        !_stopSource.IsCancellationRequested &&
        !Completion.IsCompleted;

    public async Task StartAsync(
        string sensorId,
        int logicalCpuId,
        CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The light-load monitor is already started.");
        try
        {
            await voltageProvider.InitializeAsync(cancellationToken);
            await voltageProvider.SelectSensorAsync(sensorId, cancellationToken);
            await workload.StartAsync(logicalCpuId, cancellationToken);
            if (!workload.IsRunning)
                throw new BackendException("The light-load helper did not remain running.");
            _ = await voltageProvider.PrepareMeasurementWindowAsync(cancellationToken);
            _completion = MonitorAndCleanupAsync(_stopSource.Token);
        }
        catch
        {
            await CleanupAsync();
            throw;
        }
    }

    public async Task StopAsync()
    {
        _stopSource.Cancel();
        try
        {
            await Completion;
        }
        catch (OperationCanceledException) when (_stopSource.IsCancellationRequested)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync();
        }
        catch when (Completion.IsFaulted)
        {
            // Completion already carries the monitor error; cleanup ran in its finally block.
        }
        _stopSource.Dispose();
    }

    private async Task MonitorAndCleanupAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!workload.IsRunning)
                    throw new BackendException(
                        "The light-load helper stopped or stopped responding.");
                var sample = await voltageProvider.ReadVoltageAsync(cancellationToken);
                if (!double.IsFinite(sample.VoltageV) || sample.VoltageV <= 0)
                    throw new SensorException(
                        "The selected voltage sensor returned an invalid value.");
                VoltageUpdated?.Invoke(sample);
            }
        }
        finally
        {
            await CleanupAsync();
        }
    }

    private async Task CleanupAsync()
    {
        Exception? cleanupError = null;
        try
        {
            await workload.StopAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            cleanupError = exception;
        }
        try
        {
            await voltageProvider.DisposeAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        try
        {
            await workload.DisposeAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        if (cleanupError is not null)
            throw cleanupError;
    }
}
