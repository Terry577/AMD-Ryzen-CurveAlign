// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Abstractions;

public interface IHeavyWorkloadTelemetryProvider : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken);

    Task<HeavyWorkloadTelemetrySample> ReadAsync(
        CancellationToken cancellationToken);
}

public interface IHeavyWorkloadController : IAsyncDisposable
{
    bool IsRunning { get; }

    Task Completion { get; }

    event Action<HeavyWorkloadProgress>? ProgressUpdated;

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
