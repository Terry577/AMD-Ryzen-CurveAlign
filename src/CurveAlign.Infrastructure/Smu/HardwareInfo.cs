using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;
using System.Globalization;
using System.Text.RegularExpressions;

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
    public string? PowerManagementVersion { get; init; }
    public string? PowerManagementSize { get; init; }
    public string? VcoreMap { get; init; }
}

public sealed record HardwareTopologyDetails
{
    public required int CcdCount { get; init; }
    public required int CcxCount { get; init; }
    public required int PhysicalCoreCount { get; init; }
    public required int LogicalProcessorCount { get; init; }
    public required int ThreadsPerCore { get; init; }
    public required bool SmtEnabled { get; init; }
}

public sealed record HardwareInfoSnapshot
{
    public const int CurrentSchemaVersion = 3;
    public const string CurrentBackend = "arca";
    public const string CurrentBackendVersion = "0.3.4";
    public const string CurrentCommand = "--info";

    public required int SchemaVersion { get; init; }
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public required HardwareInfoSource Source { get; init; }
    public required HardwareInfoDetails Hardware { get; init; }
    public required HardwareTopologyDetails Topology { get; init; }
    public string? DeviceId { get; init; }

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
        if (Topology is null)
            throw new InvalidDataException("Hardware information is missing its topology data.");
        if (DeviceId is not null &&
            (DeviceId.Length != 64 || DeviceId.Any(character => !Uri.IsHexDigit(character))))
        {
            throw new InvalidDataException(
                "Hardware information contains an invalid device fingerprint.");
        }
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
        var topologyUnavailable =
            Topology.CcdCount == 0 &&
            Topology.CcxCount == 0 &&
            Topology.PhysicalCoreCount == 0 &&
            Topology.LogicalProcessorCount == 0 &&
            Topology.ThreadsPerCore == 0;
        if (topologyUnavailable)
            return;
        if (Topology.CcdCount is < 1 or > 2)
            throw new InvalidDataException("Hardware information contains an unsupported CCD count.");
        if (Topology.CcxCount < Topology.CcdCount || Topology.CcxCount > 32)
            throw new InvalidDataException("Hardware information contains an invalid CCX count.");
        if (Topology.PhysicalCoreCount < Topology.CcdCount ||
            Topology.PhysicalCoreCount > 128)
            throw new InvalidDataException("Hardware information contains an invalid core count.");
        if (Topology.LogicalProcessorCount < Topology.PhysicalCoreCount ||
            Topology.LogicalProcessorCount > 256)
            throw new InvalidDataException(
                "Hardware information contains an invalid logical-processor count.");
        if (Topology.ThreadsPerCore is < 1 or > 2 ||
            Topology.SmtEnabled != (Topology.ThreadsPerCore > 1) ||
            Topology.LogicalProcessorCount !=
            checked(Topology.PhysicalCoreCount * Topology.ThreadsPerCore))
        {
            throw new InvalidDataException(
                "Hardware information contains an inconsistent SMT topology.");
        }
    }

    public CpuInfo ToCpuInfo() => new(
        "AuthenticAMD",
        Hardware.Cpu,
        Topology.PhysicalCoreCount,
        Topology.LogicalProcessorCount,
        Topology.SmtEnabled);

    private static void Require(string value, string field)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidDataException($"Hardware information is missing {field}.");
    }
}

public static partial class ArcaHardwareInfoParser
{
    private static readonly string[] ExpectedLabels =
    [
        "CPU",
        "CPUID",
        "Model",
        "Package",
        "Config",
        "Logical",
        "SMT",
        "MB Vendor",
        "MB Model",
        "BIOS",
        "Firmware",
        "SMU",
        "PM Version",
        "PM Size",
        "Vcore Map",
    ];

    public static (HardwareInfoDetails Hardware, HardwareTopologyDetails Topology) Parse(
        string output)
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

        var configuration = values["Config"];
        var configMatch = ConfigurationRegex().Match(configuration);
        var logicalProcessorMatch =
            LogicalProcessorRegex().Match(values["Logical"]);
        var smtMatch = SmtRegex().Match(values["SMT"]);
        if (!configMatch.Success &&
            !string.Equals(configuration, "N/A", StringComparison.Ordinal))
            throw new BackendException(
                $"Arca --info returned an invalid Config value: {configuration}");
        if (!logicalProcessorMatch.Success)
            throw new BackendException(
                $"Arca --info returned an invalid Logical value: " +
                $"{values["Logical"]}");
        if (!smtMatch.Success)
            throw new BackendException(
                $"Arca --info returned an invalid SMT value: {values["SMT"]}");
        if (!PowerManagementVersionRegex().IsMatch(values["PM Version"]))
            throw new BackendException(
                $"Arca --info returned an invalid PM Version value: " +
                $"{values["PM Version"]}");
        if (!PowerManagementSizeRegex().IsMatch(values["PM Size"]))
            throw new BackendException(
                $"Arca --info returned an invalid PM Size value: " +
                $"{values["PM Size"]}");
        if (!VcoreMapRegex().IsMatch(values["Vcore Map"]))
            throw new BackendException(
                $"Arca --info returned an invalid Vcore Map value: " +
                $"{values["Vcore Map"]}");
        var topology = configMatch.Success
            ? new HardwareTopologyDetails
            {
                CcdCount = int.Parse(
                    configMatch.Groups["ccd"].Value,
                    CultureInfo.InvariantCulture),
                CcxCount = int.Parse(
                    configMatch.Groups["ccx"].Value,
                    CultureInfo.InvariantCulture),
                PhysicalCoreCount = int.Parse(
                    configMatch.Groups["cores"].Value,
                    CultureInfo.InvariantCulture),
                LogicalProcessorCount = int.Parse(
                    logicalProcessorMatch.Groups["logical"].Value,
                    CultureInfo.InvariantCulture),
                ThreadsPerCore = int.Parse(
                    smtMatch.Groups["threads"].Value,
                    CultureInfo.InvariantCulture),
                SmtEnabled = string.Equals(
                    smtMatch.Groups["state"].Value,
                    "Enabled",
                    StringComparison.Ordinal),
            }
            : new HardwareTopologyDetails
            {
                CcdCount = 0,
                CcxCount = 0,
                PhysicalCoreCount = 0,
                LogicalProcessorCount = 0,
                ThreadsPerCore = 0,
                SmtEnabled = false,
            };
        var hardware = new HardwareInfoDetails
        {
            Cpu = values["CPU"],
            Cpuid = values["CPUID"],
            Model = values["Model"],
            Package = values["Package"],
            Configuration = configuration,
            MotherboardVendor = values["MB Vendor"],
            MotherboardModel = values["MB Model"],
            Bios = values["BIOS"],
            Firmware = values["Firmware"],
            Smu = values["SMU"],
            PowerManagementVersion = values["PM Version"],
            PowerManagementSize = values["PM Size"],
            VcoreMap = values["Vcore Map"],
        };
        return (hardware, topology);
    }

    [GeneratedRegex(
        @"^(?<ccd>\d+)\s+CCD\s*/\s*(?<ccx>\d+)\s+CCX\s*/\s*" +
        @"(?<cores>\d+)\s+physical\s+cores$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ConfigurationRegex();

    [GeneratedRegex(
        @"^(?<logical>\d+)\s+logical\s+processors$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LogicalProcessorRegex();

    [GeneratedRegex(
        @"^(?<state>Enabled|Disabled)\s+\((?<threads>[12])\s+" +
        @"threads?\s+per\s+core\)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SmtRegex();

    [GeneratedRegex(
        @"^0x[0-9A-Fa-f]{8}$",
        RegexOptions.CultureInvariant)]
    private static partial Regex PowerManagementVersionRegex();

    [GeneratedRegex(
        @"^0x[0-9A-Fa-f]{8}\s+bytes$",
        RegexOptions.CultureInvariant)]
    private static partial Regex PowerManagementSizeRegex();

    [GeneratedRegex(
        @"^(?:Unmapped|" +
        @"[A-Za-z0-9][A-Za-z0-9 _/-]*\s+\(entry\s+\d+,\s+" +
        @"(?:verified|structural mapping)\)|" +
        @"SMU SVI CPU Core Rail\s+\(SMN\s+0x[0-9A-Fa-f]{8},\s+" +
        @"VID bits\s+\d+:\d+,\s+(?:verified|structural mapping)\))$",
        RegexOptions.CultureInvariant)]
    private static partial Regex VcoreMapRegex();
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
        var versionResult = await ProcessRunner.RunAsync(
            _executable,
            ["--version"],
            _timeout,
            cancellationToken,
            _dotnetRoot);
        var actualVersion = RyzenSmuCliBackend.NormalizeVersionOutput(
            versionResult.StandardOutput);
        if (!string.Equals(
                actualVersion,
                HardwareInfoSnapshot.CurrentBackendVersion,
                StringComparison.Ordinal))
        {
            throw new BackendException(
                $"CurveAlign requires Arca SMU " +
                $"{HardwareInfoSnapshot.CurrentBackendVersion}, but the bundled " +
                $"component reported {actualVersion}.");
        }
        var result = await ProcessRunner.RunAsync(
            _executable,
            [HardwareInfoSnapshot.CurrentCommand],
            _timeout,
            cancellationToken,
            _dotnetRoot);
        var parsed = ArcaHardwareInfoParser.Parse(result.StandardOutput);
        var snapshot = new HardwareInfoSnapshot
        {
            SchemaVersion = HardwareInfoSnapshot.CurrentSchemaVersion,
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Source = new HardwareInfoSource
            {
                Backend = HardwareInfoSnapshot.CurrentBackend,
                Version = actualVersion,
                Command = HardwareInfoSnapshot.CurrentCommand,
            },
            Hardware = parsed.Hardware,
            Topology = parsed.Topology,
        };
        snapshot.Validate();
        return snapshot;
    }
}
