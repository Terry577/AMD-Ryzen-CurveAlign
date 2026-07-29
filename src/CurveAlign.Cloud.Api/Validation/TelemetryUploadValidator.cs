using CurveAlign.Cloud.Api.Configuration;
using CurveAlign.Cloud.Api.Contracts;
using Microsoft.Extensions.Options;

namespace CurveAlign.Cloud.Api.Validation;

public sealed class TelemetryUploadValidator(IOptions<CloudOptions> options)
{
    public static readonly IReadOnlySet<string> AllowedStages = new HashSet<string>(
        StringComparer.Ordinal)
    {
        "baseline_zero",
        "alignment_final",
        "target_profile_final",
        "manual_observation"
    };

    private readonly CloudOptions _options = options.Value;

    public IDictionary<string, string[]> Validate(TelemetryUploadRequest request)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        AddIf(request.SchemaVersion != "1.0", "schemaVersion", "Only telemetry schema 1.0 is accepted.");
        AddIf(!Guid.TryParse(request.InstallationId, out _), "installationId", "Must be an anonymous UUID.");
        AddIf(string.IsNullOrWhiteSpace(request.ConsentVersion) || request.ConsentVersion.Length > 32,
            "consentVersion", "Must contain 1 to 32 characters.");
        AddIf(string.IsNullOrWhiteSpace(request.Client.Version) || request.Client.Version.Length > 32,
            "client.version", "Must contain 1 to 32 characters.");
        AddIf(string.IsNullOrWhiteSpace(request.Client.SmuCoreVersion) || request.Client.SmuCoreVersion.Length > 32,
            "client.smuCoreVersion", "Must contain 1 to 32 characters.");
        AddIf(string.IsNullOrWhiteSpace(request.Hardware.CpuName) || request.Hardware.CpuName.Length > 160,
            "hardware.cpuName", "Must contain 1 to 160 characters.");
        AddIf(request.Hardware.CcdCount is < 1 or > 16,
            "hardware.ccdCount", "Must be between 1 and 16.");
        AddIf(request.Hardware.CoreCount is < 1 or > 256,
            "hardware.coreCount", "Must be between 1 and 256.");
        AddIf(string.IsNullOrWhiteSpace(request.MeasurementConfiguration.SensorName) ||
              request.MeasurementConfiguration.SensorName.Length > 160,
            "measurementConfiguration.sensorName", "Must contain 1 to 160 characters.");
        AddIf(request.CompletedAt < request.StartedAt,
            "completedAt", "Cannot be earlier than startedAt.");
        AddIf(request.CompletedAt - request.StartedAt > TimeSpan.FromHours(24),
            "completedAt", "A single session cannot exceed 24 hours.");
        AddIf(request.Measurements.Count is < 1,
            "measurements", "At least one measurement is required.");
        AddIf(request.Measurements.Count > _options.MaxMeasurementsPerUpload,
            "measurements", $"Cannot exceed {_options.MaxMeasurementsPerUpload} measurements.");

        for (var index = 0; index < request.Measurements.Count; index++)
        {
            var measurement = request.Measurements[index];
            var prefix = $"measurements[{index}]";

            AddIf(measurement.CcdIndex < 0 || measurement.CcdIndex >= request.Hardware.CcdCount,
                $"{prefix}.ccdIndex", "Must reference an available CCD.");
            AddIf(measurement.CoreIndex < 0 || measurement.CoreIndex >= request.Hardware.CoreCount,
                $"{prefix}.coreIndex", "Must reference an available core.");
            AddIf(!AllowedStages.Contains(measurement.Stage),
                $"{prefix}.stage", "Unknown measurement stage.");
            AddIf(measurement.FmaxMhz is < 1000 or > 10_000,
                $"{prefix}.fmaxMhz", "Must be between 1000 and 10000 MHz.");
            AddIf(measurement.CoValue is < -100 or > 100,
                $"{prefix}.coValue", "Must be between -100 and 100.");
            AddIf(measurement.Stage == "baseline_zero" && measurement.CoValue != 0,
                $"{prefix}.coValue", "A baseline_zero measurement must use CO 0.");
            AddIf(measurement.TargetVoltageMicrovolts is < 500_000 or > 2_000_000,
                $"{prefix}.targetVoltageMicrovolts", "Must be between 500000 and 2000000 µV.");
            AddIf(measurement.SampleIntervalMilliseconds is < 10 or > 10_000,
                $"{prefix}.sampleIntervalMilliseconds", "Must be between 10 and 10000 ms.");
            AddIf(measurement.SamplesMicrovolts.Count is < 1,
                $"{prefix}.samplesMicrovolts", "At least one raw sample is required.");
            AddIf(measurement.SamplesMicrovolts.Count > _options.MaxSamplesPerMeasurement,
                $"{prefix}.samplesMicrovolts",
                $"Cannot exceed {_options.MaxSamplesPerMeasurement} samples.");

            for (var sampleIndex = 0; sampleIndex < measurement.SamplesMicrovolts.Count; sampleIndex++)
            {
                var sample = measurement.SamplesMicrovolts[sampleIndex];
                if (sample is >= 500_000 and <= 2_000_000)
                {
                    continue;
                }

                Add($"{prefix}.samplesMicrovolts[{sampleIndex}]",
                    "Must be between 500000 and 2000000 µV.");
                break;
            }
        }

        return errors.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.ToArray(),
            StringComparer.Ordinal);

        void AddIf(bool condition, string key, string message)
        {
            if (condition)
            {
                Add(key, message);
            }
        }

        void Add(string key, string message)
        {
            if (!errors.TryGetValue(key, out var messages))
            {
                messages = [];
                errors[key] = messages;
            }

            messages.Add(message);
        }
    }
}
