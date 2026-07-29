using System.Text.Json;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Persistence;

public sealed class ApplicationConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };
    private readonly string _path;

    public ApplicationConfigStore(string path) => _path = Path.GetFullPath(path);

    public async Task<AppliedConfiguration?> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(_path))
            return null;
        try
        {
            await using var stream = File.OpenRead(_path);
            var configuration = await JsonSerializer.DeserializeAsync<AppliedConfiguration>(
                stream,
                JsonOptions,
                cancellationToken);
            if (configuration is null)
                throw new InvalidDataException("The saved configuration is empty.");
            Validate(configuration);
            return configuration;
        }
        catch (Exception exception) when (
            exception is JsonException or ArgumentException or IOException)
        {
            throw new InvalidDataException(
                $"Could not load the saved hardware configuration: {exception.Message}",
                exception);
        }
    }

    public async Task SaveAsync(
        AppliedConfiguration configuration,
        CancellationToken cancellationToken)
    {
        Validate(configuration);
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = _path + ".tmp";
        await using (var stream = new FileStream(
                         temporary,
                         FileMode.Create,
                         FileAccess.Write,
                         FileShare.None,
                         4096,
                         FileOptions.Asynchronous))
        {
            await JsonSerializer.SerializeAsync(
                stream,
                configuration,
                JsonOptions,
                cancellationToken);
            await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
        }
        File.Move(temporary, _path, overwrite: true);
    }

    public static AppliedConfiguration Validate(AppliedConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.SchemaVersion != AppliedConfiguration.CurrentSchemaVersion)
            throw new ArgumentException(
                $"Unsupported saved configuration schema {configuration.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(configuration.CpuManufacturer) ||
            string.IsNullOrWhiteSpace(configuration.CpuModel) ||
            configuration.EnvironmentId is null ||
            configuration.CoreToCcd is null ||
            configuration.Offsets is null ||
            configuration.SourceKind is null ||
            configuration.SourceReportPath is null ||
            configuration.TargetVoltagesByCcd is null ||
            configuration.ObservedVoltageSensorId is null ||
            configuration.ObservedVoltageSensorName is null)
            throw new ArgumentException("The saved configuration contains missing values.");
        if (configuration.EnvironmentId.Length != 64 ||
            configuration.EnvironmentId.Any(character => !Uri.IsHexDigit(character)))
            throw new ArgumentException(
                "The saved configuration environment ID must be a SHA-256 digest.");
        if (configuration.PhysicalCoreCount < 2 ||
            configuration.LogicalProcessorCount < configuration.PhysicalCoreCount ||
            configuration.CcdCount is < 1 or > 2)
            throw new ArgumentException("The saved CPU topology is invalid.");
        var expectedCoreIds = Enumerable.Range(0, configuration.PhysicalCoreCount).ToArray();
        if (!configuration.Offsets.Keys.Order().SequenceEqual(expectedCoreIds) ||
            !configuration.CoreToCcd.Keys.Order().SequenceEqual(expectedCoreIds) ||
            configuration.CoreToCcd.Values.Any(
                ccd => ccd < 0 || ccd >= configuration.CcdCount) ||
            Enumerable.Range(0, configuration.CcdCount).Any(
                ccd => !configuration.CoreToCcd.Values.Contains(ccd)))
            throw new ArgumentException(
                "The saved configuration does not contain a complete CCD/core map.");
        Limits.ValidateOffsets(configuration.Offsets);
        if (configuration.FmaxMhz is not null)
            Limits.ValidateFmax(configuration.FmaxMhz.Value);
        foreach (var pair in configuration.TargetVoltagesByCcd)
        {
            if (pair.Key < 0 ||
                pair.Key >= configuration.CcdCount ||
                !double.IsFinite(pair.Value) ||
                pair.Value <= 0)
                throw new ArgumentException("The saved target-voltage summary is invalid.");
        }
        if (configuration.ObservedVoltageV is not null)
        {
            if (!double.IsFinite(configuration.ObservedVoltageV.Value) ||
                configuration.ObservedVoltageV.Value <= 0 ||
                configuration.ObservedVoltageAtUtc is null ||
                string.IsNullOrWhiteSpace(configuration.ObservedVoltageSensorId) ||
                string.IsNullOrWhiteSpace(configuration.ObservedVoltageSensorName))
                throw new ArgumentException(
                    "The saved observed-voltage record is invalid.");
        }
        else if (configuration.ObservedVoltageAtUtc is not null ||
                 !string.IsNullOrEmpty(configuration.ObservedVoltageSensorId) ||
                 !string.IsNullOrEmpty(configuration.ObservedVoltageSensorName))
        {
            throw new ArgumentException(
                "The saved observed-voltage record is incomplete.");
        }
        return configuration;
    }
}
