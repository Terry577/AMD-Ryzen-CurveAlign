using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Smu;

public sealed record SmuTopologyValidation(
    int WindowsPhysicalCoreCount,
    int OffsetCount,
    int EnabledCoreCount,
    int PhysicalCoreSlotCount,
    IReadOnlyDictionary<int, int> EnabledCoreToPhysicalCore);

internal delegate Task<CommandResult> SmuCommandInvoker(
    string executable,
    IReadOnlyList<string> arguments,
    TimeSpan timeout,
    CancellationToken cancellationToken,
    string? dotnetRoot);

public sealed class RyzenSmuCliBackend :
    ICurveOptimizerBackend,
    IFrequencyLimitBackend,
    ICombinedHardwareStateBackend
{
    private static readonly HashSet<string> ReadOptions =
        ["--version", "--get-offsets-terse", "--get-enabled-cores", "--get-physical-cores", "--get-fmax"];
    private readonly string _executable;
    private readonly CoreTopology _topology;
    private readonly bool _writesEnabled;
    private readonly bool _legacyOutput;
    private readonly TimeSpan _timeout;
    private readonly Action<CommandResult>? _commandLogger;
    private readonly string? _dotnetRoot;

    internal SmuCommandInvoker CommandInvoker { get; set; } =
        ProcessRunner.RunAsync;

    public RyzenSmuCliBackend(
        string executable,
        CoreTopology topology,
        bool hardwareWritesEnabled,
        bool legacyOutput = false,
        TimeSpan? timeout = null,
        Action<CommandResult>? commandLogger = null,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable) ||
            !string.Equals(Path.GetExtension(_executable), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new BackendException($"SMU CLI executable not found: {_executable}");
        _topology = topology;
        _writesEnabled = hardwareWritesEnabled;
        _legacyOutput = legacyOutput;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            _timeout,
            TimeSpan.Zero,
            nameof(timeout));
        _commandLogger = commandLogger;
        _dotnetRoot = dotnetRoot;
    }

    public async Task<string> GetVersionAsync(CancellationToken cancellationToken) =>
        NormalizeVersionOutput(
            (await RunReadAsync("--version", cancellationToken)).StandardOutput);

    public static string NormalizeVersionOutput(string output)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        var line = output.Split(
                ['\r', '\n'],
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (string.IsNullOrWhiteSpace(line))
            throw new BackendException("SMU CLI returned an empty version.");

        var token = line.Split(
                [' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries)
            .LastOrDefault(part => part.Any(char.IsDigit)) ?? line;
        if (token.Length > 1 &&
            (token[0] is 'v' or 'V') &&
            char.IsDigit(token[1]))
        {
            token = token[1..];
        }
        var buildMetadata = token.IndexOf('+', StringComparison.Ordinal);
        if (buildMetadata > 0)
            token = token[..buildMetadata];
        if (string.IsNullOrWhiteSpace(token) || token.Length > 32)
            throw new BackendException("SMU CLI returned an invalid version.");
        return token;
    }

    public async Task<IReadOnlyDictionary<int, bool>> GetEnabledCoreStatusesAsync(
        CancellationToken cancellationToken) =>
        SmuOutputParser.ParseCoreLayout(
            (await RunReadAsync("--get-enabled-cores", cancellationToken)).StandardOutput
            ,
            _legacyOutput).CoreStatuses;

    public async Task<IReadOnlyDictionary<int, bool>> GetPhysicalCoreStatusesAsync(
        CancellationToken cancellationToken) =>
        SmuOutputParser.ParseCoreLayout(
            (await RunReadAsync("--get-physical-cores", cancellationToken)).StandardOutput
            ,
            _legacyOutput).CoreStatuses;

    public async Task<SmuTopologyValidation> ValidateTopologyAsync(
        CancellationToken cancellationToken)
    {
        var offsets = await GetOffsetsAsync(cancellationToken);
        var enabledLayout = SmuOutputParser.ParseCoreLayout(
            (await RunReadAsync("--get-enabled-cores", cancellationToken)).StandardOutput
            ,
            _legacyOutput);
        var physicalLayout = SmuOutputParser.ParseCoreLayout(
            (await RunReadAsync("--get-physical-cores", cancellationToken)).StandardOutput
            ,
            _legacyOutput);
        return ValidateTopology(
            _topology,
            offsets.Count,
            enabledLayout,
            physicalLayout
            ,
            _legacyOutput);
    }

    public static SmuTopologyValidation ValidateTopology(
        CoreTopology topology,
        int offsetCount,
        SmuCoreLayout enabledLayout,
        SmuCoreLayout physicalLayout
        ,
        bool legacyOutput)
    {
        var expectedCoreIds = Enumerable.Range(0, topology.PhysicalCoreIds.Count).ToArray();
        if (!topology.PhysicalCoreIds.SequenceEqual(expectedCoreIds))
            throw new BackendException(
                "Windows physical core IDs are not compact enabled-core indices.");
        if (offsetCount != expectedCoreIds.Length)
            throw new BackendException(
                $"SMU returned {offsetCount} offsets while Windows reports " +
                $"{expectedCoreIds.Length} physical cores.");
        if (enabledLayout.EnabledCoreCount != expectedCoreIds.Length)
            throw new BackendException(
                $"SMU reports {enabledLayout.EnabledCoreCount} enabled cores while Windows " +
                $"reports {expectedCoreIds.Length} physical cores.");
        if (physicalLayout.CoreStatuses.Count(pair => pair.Value) <
            enabledLayout.EnabledCoreCount)
            throw new BackendException(
                "SMU physical-core state contains fewer usable slots than the enabled-core map.");

        if (!legacyOutput)
        {
            if (!enabledLayout.EnabledCoreToPhysicalCore.Keys.Order().SequenceEqual(expectedCoreIds))
                throw new BackendException(
                    "SMU enabled-core mapping is missing or not compact from zero.");
            foreach (var physicalCore in enabledLayout.EnabledCoreToPhysicalCore.Values)
            {
                if (!enabledLayout.CoreStatuses.GetValueOrDefault(physicalCore) ||
                    !physicalLayout.CoreStatuses.GetValueOrDefault(physicalCore))
                    throw new BackendException(
                        $"SMU enabled core maps to unavailable physical slot {physicalCore}.");
            }
        }

        return new SmuTopologyValidation(
            expectedCoreIds.Length,
            offsetCount,
            enabledLayout.EnabledCoreCount,
            physicalLayout.CoreStatuses.Count,
            enabledLayout.EnabledCoreToPhysicalCore);
    }

    public async Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
        CancellationToken cancellationToken)
    {
        var result = await RunReadAsync("--get-offsets-terse", cancellationToken);
        var values = _legacyOutput
            ? SmuOutputParser.ParseLegacyOffsets(result.StandardOutput)
            : SmuOutputParser.ParseOffsets(result.StandardOutput);
        if (values.Count != _topology.PhysicalCoreIds.Count)
            throw new BackendException(
                $"SMU CLI returned {values.Count} offsets for " +
                $"{_topology.PhysicalCoreIds.Count} cores.");
        return _topology.PhysicalCoreIds
            .Zip(values)
            .ToDictionary(pair => pair.First, pair => pair.Second);
    }

    public async Task SetOffsetsAsync(
        IReadOnlyDictionary<int, int> offsets,
        CancellationToken cancellationToken)
    {
        RequireWrites();
        HardwareSafety.ValidateHardwareOffsets(offsets);
        if (!offsets.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
            throw new BackendException("Hardware writes require a complete physical-core layout.");
        var specification = string.Join(
            ",",
            _topology.PhysicalCoreIds.Select(id => $"{id}:{offsets[id]}"));
        await RunWriteAsync("--offset", specification, cancellationToken);
    }

    public async Task VerifyOffsetsAsync(
        IReadOnlyDictionary<int, int> expected,
        CancellationToken cancellationToken)
    {
        HardwareSafety.ValidateHardwareOffsets(expected);
        var actual = await GetOffsetsAsync(cancellationToken);
        var mismatches = expected.Where(pair =>
            !actual.TryGetValue(pair.Key, out var value) || value != pair.Value).ToArray();
        if (mismatches.Length != 0)
            throw new BackendException(
                "CO read-back verification failed: " +
                string.Join(", ", mismatches.Select(pair =>
                    $"{pair.Key}: expected {pair.Value}, actual {actual.GetValueOrDefault(pair.Key)}")));
    }

    public Task<CoreTopology> GetEnabledCoreMappingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_topology);
    }

    public async Task<int> GetFmaxAsync(CancellationToken cancellationToken) =>
        SmuOutputParser.ParseFmax(
            (await RunReadAsync("--get-fmax", cancellationToken)).StandardOutput);

    public async Task SetFmaxAsync(int megahertz, CancellationToken cancellationToken)
    {
        RequireWrites();
        await RunWriteAsync(
            "--set-fmax",
            HardwareSafety.ValidateFmax(megahertz).ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken);
    }

    public Task<HardwareControlState> ReadHardwareStateAsync(
        CancellationToken cancellationToken) =>
        RunHardwareStateAsync(
            offsets: null,
            fmaxMhz: null,
            cancellationToken);

    public Task<HardwareControlState> ApplyAndReadHardwareStateAsync(
        IReadOnlyDictionary<int, int>? offsets,
        int? fmaxMhz,
        CancellationToken cancellationToken)
    {
        if (offsets is null && fmaxMhz is null)
        {
            throw new ArgumentException(
                "At least one hardware state component must be supplied.");
        }
        RequireWrites();
        return RunHardwareStateAsync(offsets, fmaxMhz, cancellationToken);
    }

    private async Task<HardwareControlState> RunHardwareStateAsync(
        IReadOnlyDictionary<int, int>? offsets,
        int? fmaxMhz,
        CancellationToken cancellationToken)
    {
        if (_legacyOutput)
        {
            throw new BackendException(
                "Combined hardware state operations require the Arca backend.");
        }
        var arguments = new List<string>();
        if (offsets is not null)
        {
            HardwareSafety.ValidateHardwareOffsets(offsets);
            if (!offsets.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
            {
                throw new BackendException(
                    "Hardware writes require a complete physical-core layout.");
            }
            var specification = string.Join(
                ",",
                _topology.PhysicalCoreIds.Select(id => $"{id}:{offsets[id]}"));
            arguments.Add("--offset");
            arguments.Add(specification);
        }
        arguments.Add("--get-offsets-terse");
        if (fmaxMhz is int targetFmax)
        {
            arguments.Add("--set-fmax");
            arguments.Add(HardwareSafety.ValidateFmax(targetFmax).ToString(
                System.Globalization.CultureInfo.InvariantCulture));
        }
        arguments.Add("--get-fmax");

        var result = await CommandInvoker(
            _executable,
            arguments,
            _timeout >= TimeSpan.FromSeconds(30)
                ? _timeout
                : TimeSpan.FromSeconds(30),
            cancellationToken,
            _dotnetRoot);
        _commandLogger?.Invoke(result);
        return SmuOutputParser.ParseHardwareState(
            result.StandardOutput,
            _topology.PhysicalCoreIds.Count,
            offsets,
            fmaxMhz);
    }

    private async Task<CommandResult> RunReadAsync(
        string option,
        CancellationToken cancellationToken)
    {
        if (!ReadOptions.Contains(option))
            throw new BackendException($"Read-only SMU adapter forbids option {option}.");
        var result = await CommandInvoker(
            _executable,
            [option],
            _timeout,
            cancellationToken,
            _dotnetRoot);
        _commandLogger?.Invoke(result);
        return result;
    }

    private async Task RunWriteAsync(
        string option,
        string value,
        CancellationToken cancellationToken)
    {
        if (option is not ("--offset" or "--set-fmax"))
            throw new BackendException($"Unsupported SMU write option {option}.");
        var result = await CommandInvoker(
            _executable,
            [option, value],
            _timeout,
            cancellationToken,
            _dotnetRoot);
        _commandLogger?.Invoke(result);
    }

    private void RequireWrites()
    {
        if (!_writesEnabled)
            throw new BackendException("Hardware writes are disabled.");
    }
}
