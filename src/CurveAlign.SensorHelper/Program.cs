// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Text.Json;

namespace CurveAlign.SensorHelper;

internal static class Program
{
    private static readonly string[] CandidateTerms =
    [
        "Core VID",
        "CPU Core",
        "Vcore",
        "VDDCR",
        "SVI2",
        "SVI3",
        "TFN",
        "CPU VDD",
        "SoC",
        "Effective VID"
    ];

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
                var durationText = ReadOption(args, "--duration-ms") ?? "0";
                if (sensorId is null)
                {
                    return WriteError("INVALID_ARGUMENT", "--sensor-id is required.");
                }

                if (!int.TryParse(intervalText, out var intervalMs) || intervalMs < 10)
                {
                    return WriteError("INVALID_ARGUMENT", "--interval-ms must be at least 10.");
                }

                if (!int.TryParse(durationText, out var durationMs) || durationMs < 0)
                {
                    return WriteError("INVALID_ARGUMENT", "--duration-ms cannot be negative.");
                }

                return await Stream(sensorId, intervalMs, durationMs, cancellation.Token);
            }

            return WriteError(
                "INVALID_ARGUMENT",
                "Usage: enumerate | stream --sensor-id <id> [--interval-ms 150] "
                + "[--duration-ms 30000]");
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
                    hardware.Identifier.ToString(),
                    sensor.Identifier.ToString(),
                    hardware.Name,
                    hardware.HardwareType.ToString(),
                    sensor.Name,
                    sensor.SensorType.ToString(),
                    sensor.Value,
                    sensor.Min,
                    sensor.Max,
                    hardware.Parent?.Identifier.ToString(),
                    service.UpdateSequence,
                    IsVoltageCandidate(sensor.Name)));
        }

        return 0;
    }

    private static async Task<int> Stream(
        string sensorId,
        int intervalMs,
        int durationMs,
        CancellationToken cancellationToken)
    {
        using var durationCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        if (durationMs > 0)
        {
            durationCancellation.CancelAfter(durationMs);
        }

        var effectiveToken = durationCancellation.Token;
        using var service = new SensorService();
        service.Open();
        var (_, sensor) = service.FindVoltageSensor(sensorId);
        float? previousValue = null;
        long sequence = 0;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));

        while (!effectiveToken.IsCancellationRequested)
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
                    service.UpdateSequence,
                    changed));

            if (!await timer.WaitForNextTickAsync(effectiveToken))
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

    private static bool IsVoltageCandidate(string sensorName)
    {
        return CandidateTerms.Any(
            term => sensorName.Contains(term, StringComparison.OrdinalIgnoreCase))
            || (
                sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase)
                && sensorName.Contains("VID", StringComparison.OrdinalIgnoreCase)
            );
    }

    private static string? ReadOption(string[] args, string option)
    {
        for (var index = 0; index < args.Length - 1; index++)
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
