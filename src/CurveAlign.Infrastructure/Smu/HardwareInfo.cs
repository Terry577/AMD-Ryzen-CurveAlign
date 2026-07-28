using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Smu;

public sealed record HardwareInfoSource
{
    public required string Backend { get; init; }
    public required string Version { get; init; }
    public required string Command { get; init; }
}

public sealed record HardwareInfoDetails
{
    public required string Cpu { get; init; }
    public required string Cpuid { get; init; }
    public required string Model { get; init; }
    public required string Package { get; init; }
    public required string Configuration { get; init; }
    public required string MotherboardVendor { get; init; }
    public required string MotherboardModel { get; init; }
    public required string Bios { get; init; }
    public required string Firmware { get; init; }
    public required string Smu { get; init; }
}

public sealed record HardwareInfoSnapshot
{
    public const int CurrentSchemaVersion = 1;
    public const string CurrentBackend = "arca";
    public const string CurrentBackendVersion = "0.3.1";
    public const string CurrentCommand = "--info";

    public required int SchemaVersion { get; init; }
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public required HardwareInfoSource Source { get; init; }
    public required HardwareInfoDetails Hardware { get; init; }

    public bool IsCurrent =>
        SchemaVersion == CurrentSchemaVersion &&
        string.Equals(Source.Backend, CurrentBackend, StringComparison.Ordinal) &&
        string.Equals(Source.Version, CurrentBackendVersion, StringComparison.Ordinal) &&
        string.Equals(Source.Command, CurrentCommand, StringComparison.Ordinal);

    public void Validate()
    {
        if (SchemaVersion != CurrentSchemaVersion)
            throw new InvalidDataException($"Unsupported hardware information schema {SchemaVersion}.");
        if (CapturedAtUtc == default)
            throw new InvalidDataException("Hardware information is missing its capture time.");
        if (Source is null)
            throw new InvalidDataException("Hardware information is missing its source.");
        if (Hardware is null)
            throw new InvalidDataException("Hardware information is missing its hardware data.");
        Require(Source.Backend, "source backend");
        Require(Source.Version, "source version");
        Require(Source.Command, "source command");
        Require(Hardware.Cpu, "CPU");
        Require(Hardware.Cpuid, "CPUID");
        Require(Hardware.Model, "model");
        Require(Hardware.Package, "package");
        Require(Hardware.Configuration, "configuration");
        Require(Hardware.MotherboardVendor, "motherboard vendor");
        Require(Hardware.MotherboardModel, "motherboard model");
        Require(Hardware.Bios, "BIOS");
        Require(Hardware.Firmware, "firmware");
        Require(Hardware.Smu, "SMU");
    }

    private static void Require(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"Hardware information is missing {field}.");
    }
}

public static class ArcaHardwareInfoParser
{
    private static readonly string[] ExpectedLabels =
    [
        "CPU",
        "CPUID",
        "Model",
        "Package",
        "Config",
        "MB Vendor",
        "MB Model",
        "BIOS",
        "Firmware",
        "SMU",
    ];

    public static HardwareInfoDetails Parse(string output)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in output.Split(
                     ['\r', '\n'],
                     StringSplitOptions.RemoveEmptyEntries |
                     StringSplitOptions.TrimEntries))
        {
            var label = ExpectedLabels.FirstOrDefault(expected =>
                rawLine.StartsWith(expected, StringComparison.Ordinal) &&
                rawLine.Length > expected.Length &&
                char.IsWhiteSpace(rawLine[expected.Length]));
            if (label is null)
                throw new BackendException($"Unexpected Arca --info output line: {rawLine}");
            var value = rawLine[label.Length..].Trim();
            if (value.Length == 0)
                throw new BackendException($"Arca --info returned an empty {label} value.");
            if (!values.TryAdd(label, value))
                throw new BackendException($"Arca --info returned duplicate {label} values.");
        }

        var missing = ExpectedLabels.Where(label => !values.ContainsKey(label)).ToArray();
        if (missing.Length != 0)
            throw new BackendException(
                $"Arca --info output is missing: {string.Join(", ", missing)}.");

        return new HardwareInfoDetails
        {
            Cpu = values["CPU"],
            Cpuid = values["CPUID"],
            Model = values["Model"],
            Package = values["Package"],
            Configuration = values["Config"],
            MotherboardVendor = values["MB Vendor"],
            MotherboardModel = values["MB Model"],
            Bios = values["BIOS"],
            Firmware = values["Firmware"],
            Smu = values["SMU"],
        };
    }
}

public interface IHardwareInfoProvider
{
    Task<HardwareInfoSnapshot> CaptureAsync(CancellationToken cancellationToken);
}

public sealed class ArcaHardwareInfoProvider : IHardwareInfoProvider
{
    private readonly string _executable;
    private readonly string? _dotnetRoot;
    private readonly TimeSpan _timeout;

    public ArcaHardwareInfoProvider(
        string executable,
        string? dotnetRoot = null,
        TimeSpan? timeout = null)
    {
        _executable = Path.GetFullPath(executable);
        _dotnetRoot = string.IsNullOrWhiteSpace(dotnetRoot)
            ? null
            : Path.GetFullPath(dotnetRoot);
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
    }

    public async Task<HardwareInfoSnapshot> CaptureAsync(
        CancellationToken cancellationToken)
    {
        var result = await ProcessRunner.RunAsync(
            _executable,
            [HardwareInfoSnapshot.CurrentCommand],
            _timeout,
            cancellationToken,
            _dotnetRoot);
        var snapshot = new HardwareInfoSnapshot
        {
            SchemaVersion = HardwareInfoSnapshot.CurrentSchemaVersion,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = new HardwareInfoSource
            {
                Backend = HardwareInfoSnapshot.CurrentBackend,
                Version = HardwareInfoSnapshot.CurrentBackendVersion,
                Command = HardwareInfoSnapshot.CurrentCommand,
            },
            Hardware = ArcaHardwareInfoParser.Parse(result.StandardOutput),
        };
        snapshot.Validate();
        return snapshot;
    }
}
