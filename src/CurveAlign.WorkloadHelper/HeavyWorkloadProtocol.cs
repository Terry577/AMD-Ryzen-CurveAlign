// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json.Serialization;

namespace CurveAlign.WorkloadHelper;

internal static class HeavyWorkloadProfile
{
    public const string Name = "render_stability_v1";
    public const int Revision = 1;
    public const int WarmupMilliseconds = 10_000;
    public const int HeartbeatMilliseconds = 500;
    public const int ParentLeaseMilliseconds = 3_000;
    public const ulong SharedBytes = 64UL * 1024 * 1024;
    public const ulong BytesPerWorker = 2UL * 1024 * 1024;
    public const ulong MinimumBytes = 128UL * 1024 * 1024;
    public const ulong MaximumBytes = 512UL * 1024 * 1024;
    private const ulong AlignmentBytes = 32;

    public static ulong CalculateAllocatedBytes(
        ulong availablePhysicalBytes,
        int workerCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        var fivePercent = availablePhysicalBytes / 20;
        fivePercent -= fivePercent % AlignmentBytes;
        if (fivePercent < MinimumBytes)
        {
            throw new InvalidOperationException(
                "At least 2.5 GiB of available physical memory is required for the " +
                "heavy workload.");
        }

        var desired = checked(
            SharedBytes + BytesPerWorker * (ulong)workerCount);
        desired = Math.Clamp(desired, MinimumBytes, MaximumBytes);
        var allocated = Math.Min(desired, fivePercent);
        allocated -= allocated % AlignmentBytes;
        return allocated;
    }

    public static int StageForElapsedMilliseconds(long elapsedMilliseconds) =>
        elapsedMilliseconds switch
        {
            < 2_500 => 1,
            < 5_000 => 2,
            < 7_500 => 3,
            < WarmupMilliseconds => 4,
            _ => 4,
        };

    public static int ActiveWorkersForStage(int workerCount, int stage)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        if (stage is < 1 or > 4)
            throw new ArgumentOutOfRangeException(nameof(stage));
        return checked((workerCount * stage + 3) / 4);
    }
}

internal sealed record HeavyReadyMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("profile")] string Profile,
    [property: JsonPropertyName("revision")] int Revision,
    [property: JsonPropertyName("worker_count")] int WorkerCount,
    [property: JsonPropertyName("active_workers")] int ActiveWorkers,
    [property: JsonPropertyName("available_physical_bytes")] ulong AvailablePhysicalBytes,
    [property: JsonPropertyName("allocated_bytes")] ulong AllocatedBytes,
    [property: JsonPropertyName("shared_bytes")] ulong SharedBytes,
    [property: JsonPropertyName("instruction_set")] string InstructionSet,
    [property: JsonPropertyName("maximum_vector_bits")] int MaximumVectorBits,
    [property: JsonPropertyName("scheduler_priority")] string SchedulerPriority,
    [property: JsonPropertyName("warmup_milliseconds")] int WarmupMilliseconds,
    [property: JsonPropertyName("parent_lease_milliseconds")] int ParentLeaseMilliseconds,
    [property: JsonPropertyName("phase")] string Phase);

internal sealed record HeavyHeartbeatMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("profile")] string Profile,
    [property: JsonPropertyName("revision")] int Revision,
    [property: JsonPropertyName("phase")] string Phase,
    [property: JsonPropertyName("active_workers")] int ActiveWorkers,
    [property: JsonPropertyName("iterations")] long Iterations,
    [property: JsonPropertyName("elapsed_milliseconds")] long ElapsedMilliseconds,
    [property: JsonPropertyName("warmup_elapsed_milliseconds")] long WarmupElapsedMilliseconds,
    [property: JsonPropertyName("steady_elapsed_milliseconds")] long SteadyElapsedMilliseconds);

internal sealed record HeavyStoppedMessage(
    [property: JsonPropertyName("kind")] string Kind);

internal sealed record HeavyErrorMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
