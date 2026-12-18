// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json.Serialization;

namespace CurveAlign.WorkloadHelper;

internal sealed record ReadyMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("worker_count")] int WorkerCount,
    [property: JsonPropertyName("allocated_bytes")] ulong AllocatedBytes,
    [property: JsonPropertyName("memory_percent")] double MemoryPercent,
    [property: JsonPropertyName("instruction_set")] string InstructionSet,
    [property: JsonPropertyName("load_profile")] string LoadProfile,
    [property: JsonPropertyName("vectors_per_burst")] int VectorsPerBurst,
    [property: JsonPropertyName("pause_instructions_per_burst")] int PauseInstructionsPerBurst,
    [property: JsonPropertyName("cooperative_yield")] bool CooperativeYield,
    [property: JsonPropertyName("scheduler_priority")] string SchedulerPriority,
    [property: JsonPropertyName("load_active")] bool LoadActive);

internal sealed record HeartbeatMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("active_workers")] int ActiveWorkers,
    [property: JsonPropertyName("iterations")] long Iterations,
    [property: JsonPropertyName("load_active")] bool LoadActive);

internal sealed record StateMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("load_active")] bool LoadActive,
    [property: JsonPropertyName("request_id")] long RequestId);

internal sealed record StoppedMessage(
    [property: JsonPropertyName("kind")] string Kind);

internal sealed record ErrorMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
