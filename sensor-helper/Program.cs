using System.Diagnostics;
using System.Text.Json;

namespace CurveAlign.SensorHelper;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            if (args.Length == 1 && args[0].Equals("enumerate", StringComparison.OrdinalIgnoreCase))
            {
                return Enumerate();
            }

            if (args.Length >= 1 && args[0].Equals("stream", StringComparison.OrdinalIgnoreCase))
            {
                var sensorId = ReadOption(args, "--sensor-id");
                var intervalText = ReadOption(args, "--interval-ms") ?? "150";
                if (sensorId is null)
                {
                    return WriteError("INVALID_ARGUMENT", "--sensor-id is required.");
                }

                if (!int.TryParse(intervalText, out var intervalMs) || intervalMs < 10)
                {
                    return WriteError("INVALID_ARGUMENT", "--interval-ms must be at least 10.");
                }

                return await Stream(sensorId, intervalMs, cancellation.Token);
            }

            return WriteError(
                "INVALID_ARGUMENT",
                "Usage: enumerate | stream --sensor-id <id> [--interval-ms 150]");
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            return WriteError("HELPER_FAILURE", exception.Message);
        }
    }

    private static int Enumerate()
    {
        using var service = new SensorService();
        service.Open();
        foreach (var (hardware, sensor) in service.EnumerateVoltageSensors())
        {
            WriteJson(
                new SensorDescription(
                    "sensor",
                    sensor.Identifier.ToString(),
                    hardware.Name,
                    sensor.Name,
                    sensor.SensorType.ToString(),
                    sensor.Value));
        }

        return 0;
    }

    private static async Task<int> Stream(
        string sensorId,
        int intervalMs,
        CancellationToken cancellationToken)
    {
        using var service = new SensorService();
        service.Open();
        var (_, sensor) = service.FindVoltageSensor(sensorId);
        float? previousValue = null;
        long sequence = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));

        while (!cancellationToken.IsCancellationRequested)
        {
            service.Refresh();
            var value = sensor.Value;
            if (value is null || float.IsNaN(value.Value) || float.IsInfinity(value.Value))
            {
                WriteError("SENSOR_VALUE_INVALID", $"Sensor '{sensorId}' has no finite value.");
                return 3;
            }

            sequence++;
            var changed = previousValue is null || value.Value != previousValue.Value;
            previousValue = value;
            WriteJson(
                new VoltageReading(
                    "voltage",
                    MonotonicNanoseconds(),
                    DateTimeOffset.UtcNow,
                    sensorId,
                    value.Value,
                    sequence,
                    changed));

            if (!await timer.WaitForNextTickAsync(cancellationToken))
            {
                break;
            }
        }

        return 0;
    }

    private static long MonotonicNanoseconds()
    {
        return checked((long)(Stopwatch.GetTimestamp() * (1_000_000_000.0 / Stopwatch.Frequency)));
    }

    private static string? ReadOption(IReadOnlyList<string> args, string option)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (args[index].Equals(option, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static int WriteError(string code, string message)
    {
        WriteJson(new HelperError("error", code, message));
        return 2;
    }

    private static void WriteJson<T>(T value)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
        Console.Out.Flush();
    }
}
