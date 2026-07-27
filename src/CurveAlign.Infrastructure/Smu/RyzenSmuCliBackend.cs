using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Smu;

public sealed class RyzenSmuCliBackend :
    ICurveOptimizerBackend,
    IFrequencyLimitBackend
{
    private static readonly HashSet<string> ReadOptions =
        ["--version", "--get-offsets-terse", "--get-enabled-cores", "--get-physical-cores", "--get-fmax"];
    private readonly string _executable;
    private readonly CoreTopology _topology;
    private readonly bool _writesEnabled;
    private readonly bool _legacyOutput;
    private readonly TimeSpan _timeout;
    private readonly Action<CommandResult>? _commandLogger;

    public RyzenSmuCliBackend(
        string executable,
        CoreTopology topology,
        bool hardwareWritesEnabled,
        bool legacyOutput = false,
        TimeSpan? timeout = null,
        Action<CommandResult>? commandLogger = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable) ||
            !string.Equals(Path.GetExtension(_executable), ".exe", StringComparison.OrdinalIgnoreCase))
            throw new BackendException($"SMU CLI executable not found: {_executable}");
        _topology = topology;
        _writesEnabled = hardwareWritesEnabled;
        _legacyOutput = legacyOutput;
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        _commandLogger = commandLogger;
    }

    public async Task<string> GetVersionAsync(CancellationToken cancellationToken) =>
        (await RunReadAsync("--version", cancellationToken)).StandardOutput.Trim();

    public async Task<IReadOnlyDictionary<int, bool>> GetEnabledCoreStatusesAsync(
        CancellationToken cancellationToken) =>
        SmuOutputParser.ParseCoreStatuses(
            (await RunReadAsync("--get-enabled-cores", cancellationToken)).StandardOutput,
            _legacyOutput);

    public async Task<IReadOnlyDictionary<int, bool>> GetPhysicalCoreStatusesAsync(
        CancellationToken cancellationToken) =>
        SmuOutputParser.ParseCoreStatuses(
            (await RunReadAsync("--get-physical-cores", cancellationToken)).StandardOutput,
            _legacyOutput);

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
        Limits.ValidateOffsets(offsets);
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
        Limits.ValidateOffsets(expected);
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
            Limits.ValidateFmax(megahertz).ToString(System.Globalization.CultureInfo.InvariantCulture),
            cancellationToken);
    }

    private async Task<CommandResult> RunReadAsync(
        string option,
        CancellationToken cancellationToken)
    {
        if (!ReadOptions.Contains(option))
            throw new BackendException($"Read-only SMU adapter forbids option {option}.");
        var result = await ProcessRunner.RunAsync(
            _executable,
            [option],
            _timeout,
            cancellationToken);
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
        var result = await ProcessRunner.RunAsync(
            _executable,
            [option, value],
            _timeout,
            cancellationToken);
        _commandLogger?.Invoke(result);
    }

    private void RequireWrites()
    {
        if (!_writesEnabled)
            throw new BackendException("Hardware writes are disabled.");
    }
}
