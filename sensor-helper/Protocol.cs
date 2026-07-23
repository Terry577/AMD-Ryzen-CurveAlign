using System.Text.Json.Serialization;

namespace CurveAlign.SensorHelper;

internal sealed record SensorDescription(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("sensor_id")] string SensorId,
    [property: JsonPropertyName("hardware_name")] string HardwareName,
    [property: JsonPropertyName("sensor_name")] string SensorName,
    [property: JsonPropertyName("sensor_type")] string SensorType,
    [property: JsonPropertyName("current_value_v")] float? CurrentValueV);

internal sealed record VoltageReading(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("timestamp_ns")] long TimestampNs,
    [property: JsonPropertyName("wall_time_utc")] DateTimeOffset WallTimeUtc,
    [property: JsonPropertyName("sensor_id")] string SensorId,
    [property: JsonPropertyName("voltage_v")] float VoltageV,
    [property: JsonPropertyName("poll_sequence")] long PollSequence,
    [property: JsonPropertyName("value_changed")] bool ValueChanged);

internal sealed record HelperError(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);
