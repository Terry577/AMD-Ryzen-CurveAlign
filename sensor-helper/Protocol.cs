// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json.Serialization;

namespace CurveAlign.SensorHelper;

internal sealed record SensorDescription(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("hardware_id")] string HardwareId,
    [property: JsonPropertyName("sensor_id")] string SensorId,
    [property: JsonPropertyName("hardware_name")] string HardwareName,
    [property: JsonPropertyName("hardware_type")] string HardwareType,
    [property: JsonPropertyName("sensor_name")] string SensorName,
    [property: JsonPropertyName("sensor_type")] string SensorType,
    [property: JsonPropertyName("value")] float? Value,
    [property: JsonPropertyName("min")] float? Minimum,
    [property: JsonPropertyName("max")] float? Maximum,
    [property: JsonPropertyName("parent")] string? Parent,
    [property: JsonPropertyName("update_sequence")] long UpdateSequence,
    [property: JsonPropertyName("voltage_candidate")] bool VoltageCandidate);

internal sealed record VoltageReading(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("timestamp_ns")] long TimestampNs,
    [property: JsonPropertyName("wall_time_utc")] DateTimeOffset WallTimeUtc,
    [property: JsonPropertyName("sensor_id")] string SensorId,
    [property: JsonPropertyName("voltage_v")] float VoltageV,
    [property: JsonPropertyName("sequence")] long Sequence,
    [property: JsonPropertyName("update_sequence")] long UpdateSequence,
    [property: JsonPropertyName("value_changed")] bool ValueChanged);

internal sealed record HelperError(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
