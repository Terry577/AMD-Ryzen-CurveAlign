// SPDX-License-Identifier: GPL-3.0-only
using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Sensors;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;
using CurveAlign.Infrastructure.Workload;
using CurveAlign.Infrastructure.Diagnostics;

namespace CurveAlign.Tools;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static async Task<int> Main(string[] arguments)
    {
        try
        {
            if (arguments.Length == 0)
                return Usage();
            var command = arguments[0].ToLowerInvariant();
            var options = ParseOptions(arguments.Skip(1).ToArray());
            var result = command switch
            {
                "system" => CollectSystem(),
                "smu-probe" => await ProbeSmuAsync(options),
                "sensor-enumerate" => await EnumerateSensorsAsync(options),
                "sensor-sample" => await SampleSensorAsync(options),
                "workload-probe" => await ProbeWorkloadAsync(options),
                "hardware-diagnostics" => await RunHardwareDiagnosticsAsync(options),
                _ => throw new ArgumentException($"Unknown command: {command}"),
            };
            Console.WriteLine(JsonSerializer.Serialize(result, JsonOptions));
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(JsonSerializer.Serialize(new
            {
                Kind = "error",
                Type = exception.GetType().Name,
                exception.Message,
            }, JsonOptions));
            return 1;
        }
    }

    private static object CollectSystem()
    {
        var system = WindowsSystemProbe.CollectSystemSnapshot();
        WindowsTopologySnapshot? topology = null;
        if (system.IsWindows)
            topology = WindowsSystemProbe.CollectTopology();
        return new
        {
            System = system,
            Topology = topology,
            WriteAttempted = false,
        };
    }

    private static async Task<object> ProbeSmuAsync(Dictionary<string, string> options)
    {
        RequireWindows();
        var executable = Required(options, "executable");
        var legacy = options.ContainsKey("legacy");
        var backend = new RyzenSmuCliBackend(
            executable,
            hardwareWritesEnabled: false
            ,
            legacyOutput: legacy);
        var version = await backend.GetVersionAsync(CancellationToken.None);
        var offsets = await backend.GetOffsetsAsync(CancellationToken.None);
        int? fmax = legacy ? null : await backend.GetFmaxAsync(CancellationToken.None);
        return new
        {
            Version = version,
            OperationalCoreCount = offsets.Count,
            Offsets = offsets,
            FmaxMhz = fmax,
            WriteAttempted = false,
        };
    }

    private static async Task<object> EnumerateSensorsAsync(
        Dictionary<string, string> options)
    {
        RequireWindows();
        var sensors = await new SensorHelperClient(Required(options, "helper"))
            .EnumerateAsync(CancellationToken.None);
        return new { Sensors = sensors, WriteAttempted = false };
    }

    private static async Task<object> SampleSensorAsync(
        Dictionary<string, string> options) =>
        await CollectSensorSamplesAsync(options);

    private static async Task<SensorSampleResult> CollectSensorSamplesAsync(
        Dictionary<string, string> options)
    {
        RequireWindows();
        var helper = Required(options, "helper");
        var sensorId = Required(options, "sensor-id");
        var count = int.Parse(options.GetValueOrDefault("count", "20"), CultureInfo.InvariantCulture);
        var interval = int.Parse(
            options.GetValueOrDefault("interval-ms", "150"),
            CultureInfo.InvariantCulture);
        await using var provider = new SensorHelperVoltageProvider(helper, interval);
        await provider.InitializeAsync(CancellationToken.None);
        await provider.SelectSensorAsync(sensorId, CancellationToken.None);
        var samples = new List<VoltageSample>();
        for (var index = 0; index < count; index++)
            samples.Add(await provider.ReadVoltageAsync(CancellationToken.None));
        var summary = SensorDiagnostics.Analyze(samples, interval);
        var result = new SensorSampleResult(
            SummarizeSamples(samples),
            summary,
            samples,
            false);
        if (options.TryGetValue("output", out var output))
            await WriteSensorDiagnosticBundleAsync(output, result, samples);
        return result;
    }

    private static async Task<object> ProbeWorkloadAsync(
        Dictionary<string, string> options)
    {
        RequireWindows();
        var topology = WindowsSystemProbe.CollectTopology();
        await using var workload = new AllLogicalWorkloadController(
            Required(options, "helper"),
            topology.LogicalProcessors);
        await workload.StartAsync(topology.LogicalProcessors[0].GlobalId, CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(3));
        var pauseTimer = Stopwatch.StartNew();
        await workload.StopAsync(CancellationToken.None);
        pauseTimer.Stop();
        var paused = !workload.IsRunning;
        var resumeTimer = Stopwatch.StartNew();
        await workload.StartAsync(
            topology.LogicalProcessors[0].GlobalId,
            CancellationToken.None);
        resumeTimer.Stop();
        var resumed = workload.IsRunning;
        var result = new
        {
            workload.IsRunning,
            workload.WorkerCount,
            workload.ActiveWorkerCount,
            workload.AllocatedBytes,
            workload.InstructionSet,
            workload.LoadProfile,
            PauseResumeVerified = paused && resumed,
            PauseMilliseconds = pauseTimer.Elapsed.TotalMilliseconds,
            ResumeMilliseconds = resumeTimer.Elapsed.TotalMilliseconds,
            WriteAttempted = false,
        };
        await workload.StopAsync(CancellationToken.None);
        return result;
    }

    private static VoltageStatistics SummarizeSamples(
        List<VoltageSample> samples)
    {
        if (samples.Count == 0)
            throw new InvalidOperationException("No voltage samples were captured.");
        var values = samples.Select(sample => sample.VoltageV).ToArray();
        var mean = values.Average();
        var intervals = samples.Zip(samples.Skip(1), (left, right) =>
                (right.MonotonicNanoseconds - left.MonotonicNanoseconds) /
                1_000_000d)
            .ToArray();
        return new VoltageStatistics(
            values.Length,
            values.Min(),
            values.Max(),
            mean,
            mean,
            mean,
            Math.Sqrt(values.Average(value => Math.Pow(value - mean, 2))),
            intervals.Length == 0 ? 0 : intervals.Average(),
            intervals.Length == 0 ? 0 : intervals.Max());
    }

    private static async Task<object> RunHardwareDiagnosticsAsync(
        Dictionary<string, string> options)
    {
        var checks = new Dictionary<string, DiagnosticStatus>(StringComparer.Ordinal)
        {
            ["Windows support"] = DiagnosticStatus.NotTested,
            ["Administrator privilege"] = DiagnosticStatus.NotTested,
            ["AMD Ryzen CPU"] = DiagnosticStatus.NotTested,
            ["Physical core count"] = DiagnosticStatus.NotTested,
            ["NUMA topology"] = DiagnosticStatus.NotTested,
            ["SMU CLI read"] = DiagnosticStatus.NotTested,
            ["Voltage sensor candidates"] = DiagnosticStatus.NotTested,
            ["150 ms polling"] = DiagnosticStatus.NotTested,
            ["Underlying refresh speed"] = DiagnosticStatus.NotTested,
            ["Workload helper"] = DiagnosticStatus.NotTested,
        };
        var evidence = new Dictionary<string, object?>(StringComparer.Ordinal);
        var system = WindowsSystemProbe.CollectSystemSnapshot();
        checks["Windows support"] = system.WindowsSupported
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Fail;
        checks["Administrator privilege"] = system.IsAdministrator
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Fail;
        checks["AMD Ryzen CPU"] = system.IsRyzen
            ? DiagnosticStatus.Pass
            : DiagnosticStatus.Fail;

        WindowsTopologySnapshot? topology = null;
        if (system.WindowsSupported)
        {
            try
            {
                topology = WindowsSystemProbe.CollectTopology();
                checks["Physical core count"] =
                    WindowsSystemProbe.HasMinimumPhysicalCoreCount(topology.PhysicalCores.Count)
                        ? DiagnosticStatus.Pass
                        : DiagnosticStatus.Fail;
                checks["NUMA topology"] = topology.NumaNodes.Count > 0
                    ? DiagnosticStatus.Pass
                    : DiagnosticStatus.Unverified;
            }
            catch (Exception exception)
            {
                checks["Physical core count"] = DiagnosticStatus.Fail;
                checks["NUMA topology"] = DiagnosticStatus.Fail;
                evidence["topology_error"] = exception.Message;
            }
        }
        else
        {
            checks["Physical core count"] = DiagnosticStatus.Fail;
        }

        if (options.TryGetValue("smu-executable", out var smuExecutable))
        {
            try
            {
                var smuOptions = new Dictionary<string, string>
                {
                    ["executable"] = smuExecutable,
                };
                if (options.ContainsKey("legacy"))
                    smuOptions["legacy"] = "true";
                evidence["smu"] = await ProbeSmuAsync(smuOptions);
                checks["SMU CLI read"] = DiagnosticStatus.Pass;
            }
            catch (Exception exception)
            {
                checks["SMU CLI read"] = DiagnosticStatus.Fail;
                evidence["smu_error"] = exception.Message;
            }
        }

        IReadOnlyList<VoltageSensor>? sensors = null;
        if (options.TryGetValue("sensor-helper", out var sensorHelper))
        {
            try
            {
                sensors = await new SensorHelperClient(sensorHelper)
                    .EnumerateAsync(CancellationToken.None);
                evidence["sensors"] = sensors;
                checks["Voltage sensor candidates"] = sensors.Any(sensor =>
                    sensor.VoltageCandidate)
                    ? DiagnosticStatus.Pass
                    : DiagnosticStatus.Unverified;
            }
            catch (Exception exception)
            {
                checks["Voltage sensor candidates"] = DiagnosticStatus.Fail;
                evidence["sensor_error"] = exception.Message;
            }
        }

        if (sensorHelper is not null &&
            options.TryGetValue("sensor-id", out var sensorId))
        {
            try
            {
                var sensorOptions = new Dictionary<string, string>
                {
                    ["helper"] = sensorHelper,
                    ["sensor-id"] = sensorId,
                    ["count"] = options.GetValueOrDefault("count", "40"),
                    ["interval-ms"] = options.GetValueOrDefault("interval-ms", "150"),
                };
                if (options.TryGetValue("output", out var sensorOutput))
                    sensorOptions["output"] = sensorOutput;
                var benchmark = await CollectSensorSamplesAsync(sensorOptions);
                evidence["sensor_benchmark"] = benchmark;
                checks["150 ms polling"] = benchmark.Diagnostics.PollingStatus;
                checks["Underlying refresh speed"] = benchmark.Diagnostics.RefreshStatus;
            }
            catch (Exception exception)
            {
                checks["150 ms polling"] = DiagnosticStatus.Fail;
                checks["Underlying refresh speed"] = DiagnosticStatus.Fail;
                evidence["sensor_benchmark_error"] = exception.Message;
            }
        }

        if (options.TryGetValue("workload-helper", out var workloadHelper))
        {
            try
            {
                evidence["workload"] = await ProbeWorkloadAsync(new Dictionary<string, string>
                {
                    ["helper"] = workloadHelper,
                });
                checks["Workload helper"] = DiagnosticStatus.Pass;
            }
            catch (Exception exception)
            {
                checks["Workload helper"] = DiagnosticStatus.Fail;
                evidence["workload_error"] = exception.Message;
            }
        }

        var critical = new[]
        {
            "Windows support",
            "Administrator privilege",
            "AMD Ryzen CPU",
            "Physical core count",
            "SMU CLI read",
            "Voltage sensor candidates",
            "150 ms polling",
            "Underlying refresh speed",
            "Workload helper",
        };
        var result = new
        {
            System = system,
            Topology = topology,
            Checks = checks,
            Evidence = evidence,
            Conclusion = DiagnosticReporting.Conclusion(checks, critical),
            WriteAttempted = false,
        };
        if (options.TryGetValue("output", out var outputDirectory))
        {
            var output = Path.GetFullPath(outputDirectory);
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(
                Path.Combine(output, "hardware-diagnostics.json"),
                JsonSerializer.Serialize(result, JsonOptions) + Environment.NewLine);
        }
        return result;
    }

    private static Dictionary<string, string> ParseOptions(string[] arguments)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Unexpected argument: {argument}");
            var key = argument[2..];
            if (key == "legacy")
            {
                result[key] = "true";
                continue;
            }
            if (++index >= arguments.Length)
                throw new ArgumentException($"Missing value for --{key}.");
            result[key] = arguments[index];
        }
        return result;
    }

    private static string Required(Dictionary<string, string> options, string key) =>
        options.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"--{key} is required.");

    private static async Task WriteSensorDiagnosticBundleAsync(
        string outputDirectory,
        object summary,
        IReadOnlyList<VoltageSample> samples)
    {
        var output = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(
            Path.Combine(output, "sensor-benchmark-summary.json"),
            JsonSerializer.Serialize(summary, JsonOptions) + Environment.NewLine);
        var lines = new List<string>
        {
            "monotonic_ns,wall_time_utc,sequence,update_sequence,voltage_v,value_changed," +
            "sensor_id,provider",
        };
        lines.AddRange(samples.Select(sample => Csv(
            sample.MonotonicNanoseconds,
            sample.WallTimeUtc.ToString("O", CultureInfo.InvariantCulture),
            sample.Sequence,
            sample.UpdateSequence,
            sample.VoltageV.ToString("G17", CultureInfo.InvariantCulture),
            sample.ValueChanged.ToString().ToLowerInvariant(),
            sample.SensorId,
            sample.Provider)));
        await File.WriteAllTextAsync(
            Path.Combine(output, "sensor-benchmark.csv"),
            string.Join(Environment.NewLine, lines) + Environment.NewLine);
    }

    private static string Csv(params object?[] values) =>
        string.Join(",", values.Select(value =>
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            return text.IndexOfAny([',', '"', '\r', '\n']) >= 0
                ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
                : text;
        }));

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("This diagnostic requires Windows.");
    }

    private static int Usage()
    {
        const string smuProbeUsage = "smu-probe --executable <ryzen-smu-cli.exe> [--legacy]";
        Console.Error.WriteLine(
            $"""
            CurveAlign.Tools commands:
              system
              {smuProbeUsage}
              sensor-enumerate --helper <CurveAlign.SensorHelper.exe>
              sensor-sample --helper <exe> --sensor-id <id> [--count 20] [--interval-ms 150]
                [--output <directory>]
              workload-probe --helper <CurveAlign.WorkloadHelper.exe>
              hardware-diagnostics [--smu-executable <exe>] [--sensor-helper <exe>]
                [--sensor-id <id>] [--workload-helper <exe>] [--count 40]
                [--interval-ms 150] [--output <directory>]
            """);
        return 2;
    }

    private sealed record SensorSampleResult(
        VoltageStatistics Statistics,
        SensorDiagnosticSummary Diagnostics,
        IReadOnlyList<VoltageSample> Samples,
        bool WriteAttempted);
}
