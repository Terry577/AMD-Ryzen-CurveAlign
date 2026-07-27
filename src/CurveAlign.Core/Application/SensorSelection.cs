using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public static class SensorSelection
{
    public static VoltageSensor? SelectPreferred(
        IReadOnlyList<VoltageSensor> sensors,
        string? savedSensorId)
    {
        if (!string.IsNullOrWhiteSpace(savedSensorId))
        {
            var saved = sensors.FirstOrDefault(sensor =>
                string.Equals(sensor.SensorId, savedSensorId, StringComparison.Ordinal));
            if (saved is not null)
                return saved;
        }

        return sensors.FirstOrDefault(sensor =>
                   string.Equals(sensor.SensorName.Trim(), "Vcore", StringComparison.OrdinalIgnoreCase))
               ?? sensors.FirstOrDefault(sensor =>
                   sensor.SensorName.Contains("Vcore", StringComparison.OrdinalIgnoreCase))
               ?? (sensors.Count == 0 ? null : sensors[0]);
    }
}
