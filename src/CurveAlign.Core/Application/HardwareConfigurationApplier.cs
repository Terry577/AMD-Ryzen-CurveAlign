// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public static class HardwareConfigurationApplier
{
    public static async Task<HardwareConfigurationApplyResult> ApplyAsync(
        ICurveOptimizerBackend curveBackend,
        IReadOnlyDictionary<int, int> targetOffsets,
        IFrequencyLimitBackend? frequencyBackend,
        int? targetFmaxMhz,
        CancellationToken cancellationToken,
        Func<HardwareConfigurationApplyResult, CancellationToken, Task>? persistVerified = null,
        Action<IReadOnlyDictionary<int, int>, int?>? beforeWrite = null)
    {
        ArgumentNullException.ThrowIfNull(curveBackend);
        ArgumentNullException.ThrowIfNull(targetOffsets);
        var validatedTargetOffsets = new Dictionary<int, int>(targetOffsets);
        HardwareSafety.ValidateAppliedOffsets(validatedTargetOffsets);
        if (targetFmaxMhz is not null)
        {
            ArgumentNullException.ThrowIfNull(frequencyBackend);
            HardwareSafety.ValidateFmax(targetFmaxMhz.Value);
        }

        var observedOffsets = await curveBackend.GetOffsetsAsync(cancellationToken);
        HardwareSafety.ValidateHardwareOffsets(observedOffsets);
        var previousOffsets = new Dictionary<int, int>(observedOffsets);
        if (!previousOffsets.Keys.Order().SequenceEqual(validatedTargetOffsets.Keys.Order()))
            throw new ArgumentException(
                "The target configuration does not match the enabled physical cores.",
                nameof(targetOffsets));
        int? previousFmax = targetFmaxMhz is null
            ? null
            : HardwareSafety.ValidateFmax(await frequencyBackend!.GetFmaxAsync(cancellationToken));
        // Reject stale previews and journal the validated baseline before any write.
        // A preflight error must never enter the rollback path.
        cancellationToken.ThrowIfCancellationRequested();
        beforeWrite?.Invoke(previousOffsets, previousFmax);
        var persisting = false;
        try
        {
            await curveBackend.SetOffsetsAsync(validatedTargetOffsets, cancellationToken);
            await curveBackend.VerifyOffsetsAsync(validatedTargetOffsets, cancellationToken);
            if (targetFmaxMhz is not null)
            {
                await frequencyBackend!.SetFmaxAsync(targetFmaxMhz.Value, cancellationToken);
                var actualFmax = await frequencyBackend.GetFmaxAsync(cancellationToken);
                if (actualFmax != targetFmaxMhz.Value)
                    throw new InvalidOperationException(
                        $"FMax read-back verification failed: expected {targetFmaxMhz.Value}, " +
                        $"actual {actualFmax}.");
                await curveBackend.VerifyOffsetsAsync(validatedTargetOffsets, cancellationToken);
            }
            var verified = new HardwareConfigurationApplyResult(
                new Dictionary<int, int>(previousOffsets),
                new Dictionary<int, int>(validatedTargetOffsets),
                previousFmax,
                targetFmaxMhz);
            // Persistence is part of a combined preset transaction. Roll back using
            // the observed hardware range, including positive pre-existing CO.
            if (persistVerified is not null)
            {
                persisting = true;
                await persistVerified(verified, cancellationToken);
            }
            return verified;
        }
        catch (Exception operationError)
        {
            var rollbackErrors = new List<Exception>();
            try
            {
                await curveBackend.SetOffsetsAsync(previousOffsets, CancellationToken.None);
                await curveBackend.VerifyOffsetsAsync(previousOffsets, CancellationToken.None);
            }
            catch (Exception exception)
            {
                rollbackErrors.Add(exception);
            }
            if (previousFmax is not null)
            {
                try
                {
                    await frequencyBackend!.SetFmaxAsync(
                        previousFmax.Value,
                        CancellationToken.None);
                    var restoredFmax = await frequencyBackend.GetFmaxAsync(
                        CancellationToken.None);
                    if (restoredFmax != previousFmax.Value)
                        throw new InvalidOperationException(
                            $"FMax rollback verification failed: expected {previousFmax.Value}, " +
                            $"actual {restoredFmax}.");
                    await curveBackend.VerifyOffsetsAsync(previousOffsets, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    rollbackErrors.Add(exception);
                }
            }
            var rollbackError = rollbackErrors.Count switch
            {
                0 => null,
                1 => rollbackErrors[0],
                _ => new AggregateException(rollbackErrors),
            };
            var reason = persisting
                ? "The verified configuration could not be saved."
                : "The hardware configuration could not be applied.";
            throw new HardwareConfigurationApplyException(
                reason + (rollbackError is null
                    ? " The previous values were restored."
                    : " The previous values could not be fully restored."),
                operationError,
                rollbackError is null,
                rollbackError);
        }
    }

    public static async Task<(int PreviousFmaxMhz, int AppliedFmaxMhz)> ApplyFmaxAsync(
        IFrequencyLimitBackend frequencyBackend,
        int targetFmaxMhz,
        CancellationToken cancellationToken,
        Action<int>? beforeWrite = null)
    {
        ArgumentNullException.ThrowIfNull(frequencyBackend);
        HardwareSafety.ValidateFmax(targetFmaxMhz);
        var previous = HardwareSafety.ValidateFmax(await frequencyBackend.GetFmaxAsync(cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        beforeWrite?.Invoke(previous);
        try
        {
            await frequencyBackend.SetFmaxAsync(targetFmaxMhz, cancellationToken);
            var actual = await frequencyBackend.GetFmaxAsync(cancellationToken);
            if (actual != targetFmaxMhz)
                throw new InvalidOperationException(
                    $"FMax read-back verification failed: expected {targetFmaxMhz}, actual {actual}.");
            return (previous, targetFmaxMhz);
        }
        catch (Exception operationError)
        {
            Exception? rollbackError = null;
            try
            {
                await frequencyBackend.SetFmaxAsync(previous, CancellationToken.None);
                var restored = await frequencyBackend.GetFmaxAsync(CancellationToken.None);
                if (restored != previous)
                    throw new InvalidOperationException(
                        $"FMax rollback verification failed: expected {previous}, actual {restored}.");
            }
            catch (Exception exception)
            {
                rollbackError = exception;
            }
            throw new HardwareConfigurationApplyException(
                rollbackError is null
                    ? "FMax could not be applied. The previous value was restored."
                    : "FMax application failed and the previous value could not be restored.",
                operationError,
                rollbackError is null,
                rollbackError);
        }
    }
}
