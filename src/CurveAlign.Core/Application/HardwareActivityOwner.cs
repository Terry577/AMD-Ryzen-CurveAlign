// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Application;

public sealed class HardwareActivityOwner : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Func<ValueTask>? _activeCleanup;
    private long _generation;
    private bool _disposed;

    public async Task<HardwareActivityLease> ReplaceAsync(
        Func<ValueTask> cleanup,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await StopActiveCoreAsync();
            var generation = checked(++_generation);
            _activeCleanup = cleanup;
            return new HardwareActivityLease(this, generation);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopActiveAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await StopActiveCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<HardwareActivityOperation> BeginOperationAsync(
        CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var lease = await ReplaceAsync(
            () => new ValueTask(completion.Task),
            cancellationToken);
        return new HardwareActivityOperation(lease, completion);
    }

    private async ValueTask ReleaseAsync(long generation)
    {
        await _gate.WaitAsync();
        try
        {
            if (generation == _generation)
                await StopActiveCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask StopActiveCoreAsync()
    {
        var cleanup = _activeCleanup;
        _activeCleanup = null;
        if (cleanup is not null)
            await cleanup();
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_disposed)
                return;
            _disposed = true;
            await StopActiveCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    public sealed class HardwareActivityLease : IAsyncDisposable
    {
        private HardwareActivityOwner? _owner;
        private readonly long _generation;

        internal HardwareActivityLease(HardwareActivityOwner owner, long generation)
        {
            _owner = owner;
            _generation = generation;
        }

        public async ValueTask DisposeAsync()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            if (owner is not null)
                await owner.ReleaseAsync(_generation);
        }
    }

    public sealed class HardwareActivityOperation : IAsyncDisposable
    {
        private HardwareActivityLease? _lease;
        private readonly TaskCompletionSource _completion;

        internal HardwareActivityOperation(
            HardwareActivityLease lease,
            TaskCompletionSource completion)
        {
            _lease = lease;
            _completion = completion;
        }

        public async ValueTask DisposeAsync()
        {
            var lease = Interlocked.Exchange(ref _lease, null);
            if (lease is null)
                return;
            _completion.TrySetResult();
            await lease.DisposeAsync();
        }
    }
}
