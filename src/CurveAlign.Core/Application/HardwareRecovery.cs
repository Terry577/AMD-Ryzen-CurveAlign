// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public sealed record RestoreResult(
    bool Success,
    int Attempts,
    IReadOnlyDictionary<int, int> Offsets,
    string? Error = null);

public sealed record FmaxRestoreResult(
    bool Success,
    int Attempts,
    int? Megahertz,
    string? Error = null);

public static class HardwareRecovery
{
    public static async Task<RestoreResult> RestoreAllCoresToZeroAsync(
        ICurveOptimizerBackend backend,
        int maximumAttempts = 2)
    {
        var topology = await backend.GetEnabledCoreMappingAsync(CancellationToken.None);
        var expected = topology.PhysicalCoreIds.ToDictionary(id => id, _ => 0);
        return await RestoreOffsetsAsync(backend, expected, maximumAttempts);
    }

    public static async Task<RestoreResult> RestoreOffsetsAsync(
        ICurveOptimizerBackend backend,
        IReadOnlyDictionary<int, int> expectedOffsets,
        int maximumAttempts = 2)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(expectedOffsets);
        HardwareSafety.ValidateHardwareOffsets(expectedOffsets);
        var expected = new Dictionary<int, int>(expectedOffsets);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumAttempts, 1);
        Exception? lastError = null;
        for (var attempt = 1; attempt <= maximumAttempts; attempt++)
        {
            try
            {
                await backend.SetOffsetsAsync(expected, CancellationToken.None);
                await backend.VerifyOffsetsAsync(expected, CancellationToken.None);
                var actual = await backend.GetOffsetsAsync(CancellationToken.None);
                HardwareSafety.ValidateHardwareOffsets(actual);
                if (!OffsetsEqual(actual, expected))
                    throw new BackendException(
                        $"CO restoration verification returned unexpected offsets: " +
                        $"{string.Join(", ", actual.Select(pair => $"{pair.Key}:{pair.Value}"))}");
                return new RestoreResult(true, attempt, actual);
            }
            catch (Exception exception)
            {
                lastError = exception;
            }
        }

        try
        {
            var actual = await backend.GetOffsetsAsync(CancellationToken.None);
            HardwareSafety.ValidateHardwareOffsets(actual);
            return new RestoreResult(
                false,
                maximumAttempts,
                actual,
                lastError?.Message);
        }
        catch
        {
            return new RestoreResult(false, maximumAttempts, new Dictionary<int, int>(), lastError?.Message);
        }
    }

    public static async Task<FmaxRestoreResult> RestoreFmaxAsync(
        IFrequencyLimitBackend backend,
        int originalMhz,
        int maximumAttempts = 2)
    {
        var expected = HardwareSafety.ValidateFmax(originalMhz);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumAttempts, 1);
        Exception? lastError = null;
        for (var attempt = 1; attempt <= maximumAttempts; attempt++)
        {
            try
            {
                await backend.SetFmaxAsync(expected, CancellationToken.None);
                var actual = HardwareSafety.ValidateFmax(
                    await backend.GetFmaxAsync(CancellationToken.None));
                if (actual != expected)
                    throw new BackendException(
                        $"FMax restoration expected {expected} MHz but read {actual} MHz.");
                return new FmaxRestoreResult(true, attempt, actual);
            }
            catch (Exception exception)
            {
                lastError = exception;
            }
        }

        try
        {
            return new FmaxRestoreResult(
                false,
                maximumAttempts,
                HardwareSafety.ValidateFmax(await backend.GetFmaxAsync(CancellationToken.None)),
                lastError?.Message);
        }
        catch
        {
            return new FmaxRestoreResult(false, maximumAttempts, null, lastError?.Message);
        }
    }

    private static bool OffsetsEqual(
        IReadOnlyDictionary<int, int> left,
        Dictionary<int, int> right) =>
        left.Count == right.Count && left.All(pair =>
            right.TryGetValue(pair.Key, out var value) && value == pair.Value);
}
