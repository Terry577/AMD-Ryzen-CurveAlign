// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Application;

namespace CurveAlign.App.Presentation;

public sealed partial class MainViewModel
{
    private readonly HardwareActivityOwner _hardwareActivityOwner = new();
    private readonly Dictionary<object, OwnedHardwareActivity> _ownedHardwareActivities = [];
    private readonly object _ownedHardwareActivityGate = new();

    private sealed class OwnedHardwareActivity(Func<ValueTask> cleanup)
    {
        private readonly object _cleanupGate = new();
        private Task? _cleanupTask;
        private int _revokedByOwner;

        internal HardwareActivityOwner.HardwareActivityLease? Lease { get; set; }

        internal ValueTask StopAsync()
        {
            lock (_cleanupGate)
                return new ValueTask(_cleanupTask ??= RunCleanupAsync());
        }

        internal ValueTask StopFromOwnerAsync()
        {
            Volatile.Write(ref _revokedByOwner, 1);
            return StopAsync();
        }

        internal bool RevokedByOwner => Volatile.Read(ref _revokedByOwner) != 0;

        private async Task RunCleanupAsync() => await cleanup();
    }

    internal Task StopHardwareActivityAsync(CancellationToken cancellationToken) =>
        _hardwareActivityOwner.StopActiveAsync(cancellationToken);

    private async Task RegisterOwnedHardwareActivityAsync(
        object key,
        Func<ValueTask> cleanup,
        CancellationToken cancellationToken)
    {
        var owned = new OwnedHardwareActivity(cleanup);
        owned.Lease = await _hardwareActivityOwner.ReplaceAsync(
            owned.StopFromOwnerAsync,
            cancellationToken);
        lock (_ownedHardwareActivityGate)
            _ownedHardwareActivities.Add(key, owned);
    }

    internal async Task EndOwnedHardwareActivityAsync(object key)
    {
        OwnedHardwareActivity? owned;
        lock (_ownedHardwareActivityGate)
            _ownedHardwareActivities.Remove(key, out owned);
        if (owned is null)
            return;
        // ReplaceAsync already owns and awaits the revoked cleanup. Calling
        // StopAsync or disposing its lease here would re-enter the owner's
        // serialization gate from a completion observer.
        if (owned.RevokedByOwner)
            return;
        await owned.StopAsync();
        if (owned.Lease is not null)
            await owned.Lease.DisposeAsync();
    }

    private Task<HardwareActivityOwner.HardwareActivityOperation>
        BeginHardwareOperationAsync(CancellationToken cancellationToken) =>
        _hardwareActivityOwner.BeginOperationAsync(cancellationToken);
}
