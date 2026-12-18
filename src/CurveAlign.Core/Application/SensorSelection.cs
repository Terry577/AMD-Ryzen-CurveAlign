// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public static class SensorSelection
{
    public static VoltageSensor? SelectPreferred(
        IReadOnlyList<VoltageSensor> sensors,
        string? savedSensorId,
        string? savedHardwareId = null,
        string? savedSensorName = null)
    {
        var usable = sensors.Where(sensor =>
            string.Equals(sensor.SensorType, "Voltage", StringComparison.OrdinalIgnoreCase) &&
            sensor.CurrentValueV is > 0 &&
            double.IsFinite(sensor.CurrentValueV.Value)).ToArray();
        if (!string.IsNullOrWhiteSpace(savedSensorId))
        {
            var saved = usable.FirstOrDefault(sensor =>
                string.Equals(sensor.SensorId, savedSensorId, StringComparison.Ordinal) &&
                string.Equals(sensor.SensorName, savedSensorName, StringComparison.Ordinal) &&
                (string.Equals(sensor.HardwareId, savedHardwareId, StringComparison.Ordinal) ||
                 string.Equals(
                     sensor.HardwareName,
                     savedHardwareId,
                     StringComparison.Ordinal)));
            if (saved is not null)
                return saved;
        }

        return usable.FirstOrDefault(sensor =>
                   string.Equals(sensor.SensorName.Trim(), "Vcore", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(sensor.HardwareType, "Cpu", StringComparison.OrdinalIgnoreCase))
               ?? usable.FirstOrDefault(sensor =>
                   sensor.SensorName.Contains("Vcore", StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(sensor.HardwareType, "Cpu", StringComparison.OrdinalIgnoreCase))
               ?? usable.FirstOrDefault(sensor =>
                   string.Equals(sensor.SensorName.Trim(), "Vcore", StringComparison.OrdinalIgnoreCase))
               ?? usable.FirstOrDefault(sensor =>
                   sensor.SensorName.Contains("Vcore", StringComparison.OrdinalIgnoreCase));
    }
}
