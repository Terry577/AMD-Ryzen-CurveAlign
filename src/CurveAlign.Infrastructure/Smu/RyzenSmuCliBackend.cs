// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Smu;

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
        ["--version", "--get-offsets-terse", "--get-fmax"];
    private readonly string _executable;
    private readonly CoreTopology? _topology;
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

    /// <summary>
    /// Creates a read-only probe before the operational core count is known.
    /// Only compact state reads are available until a CoreTopology-backed
    /// instance is created.
    /// </summary>
    public RyzenSmuCliBackend(
        string executable,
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
        _topology = null;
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

    public async Task ValidateTopologyAsync(
        CancellationToken cancellationToken)
    {
        if (_topology is null)
            throw new BackendException(
                "Operational core topology is unavailable for validation.");
        var offsets = await GetOffsetsAsync(cancellationToken);
        if (!offsets.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
        {
            throw new BackendException(
                $"The operational CO layout changed: CurveAlign initialized " +
                $"{_topology.PhysicalCoreIds.Count} compact offsets, but the SMU now " +
                $"returns {offsets.Count}. Detect the environment again.");
        }
    }

    public async Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
        CancellationToken cancellationToken)
    {
        var result = await RunReadAsync("--get-offsets-terse", cancellationToken);
        var values = _legacyOutput
            ? SmuOutputParser.ParseLegacyOffsets(result.StandardOutput)
            : SmuOutputParser.ParseOffsets(result.StandardOutput);
        if (values.Count == 0)
            throw new BackendException("SMU CLI returned no operational CO offsets.");
        return values
            .Select((value, index) => (index, value))
            .ToDictionary(pair => pair.index, pair => pair.value);
    }

    public async Task SetOffsetsAsync(
        IReadOnlyDictionary<int, int> offsets,
        CancellationToken cancellationToken)
    {
        RequireWrites();
        HardwareSafety.ValidateHardwareOffsets(offsets);
        RequireCompactOffsets(offsets);
        var specification = string.Join(
            ",",
            offsets.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
        await RunWriteAsync("--offset", specification, cancellationToken);
    }

    public async Task VerifyOffsetsAsync(
        IReadOnlyDictionary<int, int> expected,
        CancellationToken cancellationToken)
    {
        HardwareSafety.ValidateHardwareOffsets(expected);
        RequireCompactOffsets(expected);
        var actual = await GetOffsetsAsync(cancellationToken);
        if (!actual.Keys.Order().SequenceEqual(expected.Keys.Order()))
        {
            throw new BackendException(
                "CO read-back verification failed because the compact operational " +
                "layout changed during the write.");
        }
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
        return Task.FromResult(
            _topology ??
            throw new BackendException("Operational core topology is unavailable."));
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
            RequireCompactOffsets(offsets);
            var specification = string.Join(
                ",",
                offsets.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value}"));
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
            offsets?.Count ??
            _topology?.PhysicalCoreIds.Count ??
            throw new BackendException(
                "Operational core count is required for a combined hardware-state read."),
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

    private void RequireCompactOffsets(
        IReadOnlyDictionary<int, int> offsets)
    {
        if (_topology is null ||
            !offsets.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
        {
            throw new BackendException(
                "Hardware writes require every compact operational CO index " +
                "from the initialized topology.");
        }
    }
}
