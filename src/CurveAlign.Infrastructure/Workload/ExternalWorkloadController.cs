// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;

namespace CurveAlign.Infrastructure.Workload;

public sealed class ExternalWorkloadController : IWorkloadController
{
    public bool IsRunning { get; private set; }

    public Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        IsRunning = false;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
