// SPDX-License-Identifier: GPL-3.0-only
using LibreHardwareMonitor.Hardware;

namespace CurveAlign.SensorHelper;

internal sealed class SensorService : IDisposable
{
    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsMotherboardEnabled = true,
        IsNetworkEnabled = false,
    };

    private bool _open;

    public long UpdateSequence { get; private set; }

    public void Open()
    {
        if (_open)
        {
            return;
        }

        _computer.Open();
        _open = true;
        Refresh();
    }

    public IReadOnlyList<(IHardware Hardware, ISensor Sensor)> EnumerateVoltageSensors()
    {
        EnsureOpen();
        Refresh();
        var sensors = new List<(IHardware Hardware, ISensor Sensor)>();
        foreach (var hardware in VoltageHardware())
        {
            CollectVoltageSensors(hardware, sensors);
        }

        return sensors;
    }

    public (IHardware Hardware, ISensor Sensor) FindVoltageSensor(string sensorId)
    {
        var match = EnumerateVoltageSensors()
            .FirstOrDefault(item => item.Sensor.Identifier.ToString() == sensorId);
        if (match.Sensor is null)
        {
            throw new InvalidOperationException($"Voltage sensor '{sensorId}' was not found.");
        }

        return match;
    }

    public void Refresh()
    {
        EnsureOpen();
        foreach (var hardware in VoltageHardware())
        {
            UpdateRecursive(hardware);
        }

        UpdateSequence++;
    }

    public void Dispose()
    {
        if (_open)
        {
            _computer.Close();
            _open = false;
        }
    }

    private IEnumerable<IHardware> VoltageHardware()
    {
        return _computer.Hardware.Where(
            hardware =>
                hardware.HardwareType == HardwareType.Cpu
                || hardware.HardwareType == HardwareType.Motherboard);
    }

    private static void UpdateRecursive(IHardware hardware)
    {
        hardware.Update();
        foreach (var subHardware in hardware.SubHardware)
        {
            UpdateRecursive(subHardware);
        }
    }

    private static void CollectVoltageSensors(
        IHardware hardware,
        ICollection<(IHardware Hardware, ISensor Sensor)> output)
    {
        foreach (var sensor in hardware.Sensors.Where(sensor => sensor.SensorType == SensorType.Voltage))
        {
            output.Add((hardware, sensor));
        }

        foreach (var subHardware in hardware.SubHardware)
        {
            CollectVoltageSensors(subHardware, output);
        }
    }

    private void EnsureOpen()
    {
        if (!_open)
        {
            throw new InvalidOperationException("Sensor service is not open.");
        }
    }
}
