namespace CurveAlign.Compute.Node.Persistence;

public sealed class KeyedLockProvider : IDisposable
{
    private const int StripeCount = 1024;
    private readonly SemaphoreSlim[] _locks = Enumerable
        .Range(0, StripeCount)
        .Select(_ => new SemaphoreSlim(1, 1))
        .ToArray();

    public async ValueTask<IDisposable> AcquireAsync(
        Guid key,
        CancellationToken cancellationToken = default)
    {
        var semaphore = _locks[(uint)key.GetHashCode() % StripeCount];
        await semaphore.WaitAsync(cancellationToken);
        return new Releaser(semaphore);
    }

    public void Dispose()
    {
        foreach (var semaphore in _locks)
            semaphore.Dispose();
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;

        public void Dispose() =>
            Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
