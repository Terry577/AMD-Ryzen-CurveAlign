using System.Text.Json.Serialization;

namespace CurveAlign.WorkloadHelper;

internal sealed record ReadyMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("worker_count")] int WorkerCount,
    [property: JsonPropertyName("allocated_bytes")] ulong AllocatedBytes,
    [property: JsonPropertyName("memory_percent")] double MemoryPercent,
    [property: JsonPropertyName("instruction_set")] string InstructionSet);

internal sealed record HeartbeatMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("active_workers")] int ActiveWorkers,
    [property: JsonPropertyName("iterations")] long Iterations);

internal sealed record StoppedMessage(
    [property: JsonPropertyName("kind")] string Kind);

internal sealed record ErrorMessage(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
