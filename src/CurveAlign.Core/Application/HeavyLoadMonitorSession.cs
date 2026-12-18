// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public sealed record HeavyLoadMonitorOptions
{
    public TimeSpan InitialTelemetryTimeout { get; init; } =
        TimeSpan.FromSeconds(5);

    public TimeSpan TelemetryTimeout { get; init; } =
        TimeSpan.FromSeconds(1.5);

    public void Validate()
    {
        if (InitialTelemetryTimeout <= TimeSpan.Zero ||
            TelemetryTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentException(
                "Heavy-load telemetry timeouts must be positive.");
        }
    }
}

public sealed class HeavyLoadMonitorSession : IAsyncDisposable
{
    private readonly IHeavyWorkloadController _workload;
    private readonly IHeavyWorkloadTelemetryProvider _telemetry;
    private readonly HeavyLoadMonitorOptions _options;
    private readonly CancellationTokenSource _stopSource = new();
    private Task? _completion;
    private int _lastPhase = (int)HeavyWorkloadPhase.Starting;
    private int _started;
    private int _cleanupStarted;
    private int _disposed;

    public HeavyLoadMonitorSession(
        IHeavyWorkloadController workload,
        IHeavyWorkloadTelemetryProvider telemetry,
        HeavyLoadMonitorOptions? options = null)
    {
        _workload = workload ?? throw new ArgumentNullException(nameof(workload));
        _telemetry = telemetry ?? throw new ArgumentNullException(nameof(telemetry));
        _options = options ?? new HeavyLoadMonitorOptions();
        _options.Validate();
    }

    public event Action<HeavyWorkloadTelemetrySample>? TelemetryUpdated;

    public event Action<HeavyWorkloadPhase>? PhaseChanged;

    public event Action<HeavyWorkloadProgress>? ProgressUpdated;

    public Task Completion => _completion ?? Task.CompletedTask;

    public bool IsRunning =>
        Volatile.Read(ref _started) != 0 &&
        !_stopSource.IsCancellationRequested &&
        !Completion.IsCompleted &&
        _workload.IsRunning;

    public HeavyWorkloadPhase CurrentPhase =>
        (HeavyWorkloadPhase)Volatile.Read(ref _lastPhase);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _disposed) != 0,
            this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException(
                "The heavy-load monitor is already started.");
        }

        try
        {
            await _telemetry.StartAsync(cancellationToken);
            var firstSample = await ReadTelemetryAsync(
                _options.InitialTelemetryTimeout,
                cancellationToken);
            ValidateTelemetrySample(firstSample, previous: null);

            _workload.ProgressUpdated += WorkloadProgressUpdated;
            await _workload.StartAsync(cancellationToken);
            if (!_workload.IsRunning)
            {
                throw new BackendException(
                    "The heavy-workload helper did not remain running.");
            }

            TelemetryUpdated?.Invoke(firstSample);
            _completion = MonitorAndCleanupAsync(
                firstSample,
                _stopSource.Token);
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
        catch (OperationCanceledException) when (
            _stopSource.IsCancellationRequested)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        try
        {
            await StopAsync();
        }
        catch when (Completion.IsFaulted)
        {
            // Completion preserves the original monitor failure. Cleanup has
            // already run in the monitor's finally block.
        }
        await CleanupAsync();
        _stopSource.Dispose();
    }

    private async Task MonitorAndCleanupAsync(
        HeavyWorkloadTelemetrySample previous,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_workload.IsRunning)
                {
                    await ObserveUnexpectedWorkloadCompletionAsync();
                }

                using var readCancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);
                var readTask = ReadTelemetryAsync(
                    _options.TelemetryTimeout,
                    readCancellation.Token);
                var completed = await Task.WhenAny(
                    readTask,
                    _workload.Completion);
                if (completed == _workload.Completion)
                {
                    readCancellation.Cancel();
                    try
                    {
                        await readTask;
                    }
                    catch (OperationCanceledException) when (
                        readCancellation.IsCancellationRequested)
                    {
                    }
                    await ObserveUnexpectedWorkloadCompletionAsync();
                }

                var sample = await readTask;
                ValidateTelemetrySample(sample, previous);
                previous = sample;
                TelemetryUpdated?.Invoke(sample);
            }
        }
        finally
        {
            await CleanupAsync();
        }
    }

    private async Task ObserveUnexpectedWorkloadCompletionAsync()
    {
        await _workload.Completion;
        throw new BackendException(
            "The heavy-workload helper stopped unexpectedly.");
    }

    private async Task<HeavyWorkloadTelemetrySample> ReadTelemetryAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);
        try
        {
            return await _telemetry.ReadAsync(linked.Token);
        }
        catch (OperationCanceledException) when (
            timeoutSource.IsCancellationRequested &&
            !cancellationToken.IsCancellationRequested)
        {
            throw new BackendException(
                "Heavy-load telemetry stopped responding.");
        }
    }

    private void WorkloadProgressUpdated(HeavyWorkloadProgress progress)
    {
        ProgressUpdated?.Invoke(progress);
        SetPhase(progress.Phase);
    }

    private void SetPhase(HeavyWorkloadPhase phase)
    {
        var previous = (HeavyWorkloadPhase)Interlocked.Exchange(
            ref _lastPhase,
            (int)phase);
        if (phase == previous)
            return;
        PhaseChanged?.Invoke(phase);
    }

    private async Task CleanupAsync()
    {
        if (Interlocked.Exchange(ref _cleanupStarted, 1) != 0)
            return;

        Exception? cleanupError = null;
        try
        {
            await _workload.StopAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            cleanupError = exception;
        }
        finally
        {
            _workload.ProgressUpdated -= WorkloadProgressUpdated;
        }
        try
        {
            await _telemetry.DisposeAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        try
        {
            await _workload.DisposeAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        SetPhase(HeavyWorkloadPhase.Stopped);
        if (cleanupError is not null)
            throw cleanupError;
    }

    internal static void ValidateTelemetrySample(
        HeavyWorkloadTelemetrySample sample,
        HeavyWorkloadTelemetrySample? previous)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (sample.Sequence < 0 ||
            sample.ElapsedMilliseconds < 0 ||
            !double.IsFinite(sample.VcoreVolts) ||
            sample.VcoreVolts is <= 0 or > 2.0 ||
            !double.IsFinite(sample.CpuTemperatureCelsius) ||
            sample.CpuTemperatureCelsius is < -50 or > 150 ||
            string.IsNullOrWhiteSpace(sample.Source))
        {
            throw new SensorException(
                "The heavy-load telemetry source returned an invalid sample.");
        }
        if (previous is not null &&
            (sample.Sequence <= previous.Sequence ||
             sample.ElapsedMilliseconds <= previous.ElapsedMilliseconds))
        {
            throw new SensorException(
                "The heavy-load telemetry source returned a stale sample.");
        }
    }
}
