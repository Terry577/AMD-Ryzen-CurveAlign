// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Sensors;

public sealed record SmuVcoreStreamReading(
    long Sequence,
    long ElapsedMilliseconds,
    DateTimeOffset WallTimeUtc,
    double VoltageV);

internal sealed class SmuVcoreStreamTracker
{
    private readonly int _maximumConsecutiveDuplicateTimestamps;
    private long? _lastSequence;
    private long? _lastElapsedMilliseconds;
    private int _consecutiveDuplicateTimestamps;

    public SmuVcoreStreamTracker(int maximumConsecutiveDuplicateTimestamps)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(
            maximumConsecutiveDuplicateTimestamps,
            1);
        _maximumConsecutiveDuplicateTimestamps =
            maximumConsecutiveDuplicateTimestamps;
    }

    public bool TryAdvance(SmuVcoreStreamReading reading)
    {
        if (_lastSequence is not null &&
            reading.Sequence != checked(_lastSequence.Value + 1))
        {
            throw new SensorException(
                $"Arca SMU Vcore sequence jumped from {_lastSequence} " +
                $"to {reading.Sequence}.");
        }
        if (_lastElapsedMilliseconds is not null &&
            reading.ElapsedMilliseconds < _lastElapsedMilliseconds)
        {
            throw new SensorException(
                "Arca SMU Vcore timestamps went backwards.");
        }

        // A duplicate elapsed timestamp still represents a consumed stream item.
        // Advance the sequence so the following sample remains contiguous, but do
        // not expose the duplicate to the measurement pipeline.
        _lastSequence = reading.Sequence;
        if (_lastElapsedMilliseconds == reading.ElapsedMilliseconds)
        {
            _consecutiveDuplicateTimestamps++;
            if (_consecutiveDuplicateTimestamps >=
                _maximumConsecutiveDuplicateTimestamps)
            {
                throw new SensorException(
                    "Arca SMU Vcore timestamps did not advance for " +
                    $"{_consecutiveDuplicateTimestamps} consecutive samples.");
            }
            return false;
        }

        _lastElapsedMilliseconds = reading.ElapsedMilliseconds;
        _consecutiveDuplicateTimestamps = 0;
        return true;
    }

    public void Reset()
    {
        _lastSequence = null;
        _lastElapsedMilliseconds = null;
        _consecutiveDuplicateTimestamps = 0;
    }
}

public static partial class SmuVcoreProtocol
{
    public static double ParseCurrentVoltage(string output)
    {
        var match = CurrentVoltageRegex().Match(output);
        if (!match.Success ||
            !double.TryParse(
                match.Groups["voltage"].Value,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var voltage))
        {
            throw new SensorException(
                "Arca SMU returned an invalid --get-vcore response.");
        }
        return ValidateVoltage(voltage);
    }

    public static SmuVcoreStreamReading ParseStreamReading(string line)
    {
        var fields = line.Split('\t');
        if (fields.Length != 5 ||
            !string.Equals(fields[0], "VCORE", StringComparison.Ordinal) ||
            !long.TryParse(
                fields[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var sequence) ||
            sequence < 0 ||
            !long.TryParse(
                fields[2],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var elapsedMilliseconds) ||
            elapsedMilliseconds < 0 ||
            !HasExplicitTimeZone(fields[3]) ||
            !DateTimeOffset.TryParseExact(
                fields[3],
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var wallTime) ||
            !SixDecimalVoltageRegex().IsMatch(fields[4]) ||
            !double.TryParse(
                fields[4],
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var voltage))
        {
            throw new SensorException(
                "Arca SMU returned an invalid --stream-vcore sample.");
        }
        return new SmuVcoreStreamReading(
            sequence,
            elapsedMilliseconds,
            wallTime.ToUniversalTime(),
            ValidateVoltage(voltage));
    }

    private static double ValidateVoltage(double voltage)
    {
        if (!double.IsFinite(voltage) || voltage is <= 0 or > 2.0)
            throw new SensorException("Arca SMU returned an invalid Vcore value.");
        return voltage;
    }

    private static bool HasExplicitTimeZone(string value)
    {
        if (value.EndsWith('Z') || value.EndsWith('z'))
            return true;
        if (value.Length < 6)
            return false;
        var offset = value[^6..];
        return offset[0] is '+' or '-' &&
               char.IsDigit(offset[1]) &&
               char.IsDigit(offset[2]) &&
               offset[3] == ':' &&
               char.IsDigit(offset[4]) &&
               char.IsDigit(offset[5]);
    }

    [GeneratedRegex(
        @"\ACurrent Vcore: (?<voltage>[0-9]+\.[0-9]{6}) V\.(?:\r?\n)?\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex CurrentVoltageRegex();

    [GeneratedRegex(
        @"\A[0-9]+\.[0-9]{6}\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex SixDecimalVoltageRegex();
}

public sealed class SmuVcoreClient
{
    public const string SensorId = "arca-smu/vcore";
    public const string HardwareId = "arca-smu/cpu";

    private readonly string _executable;
    private readonly TimeSpan _timeout;
    private readonly string? _dotnetRoot;

    public SmuVcoreClient(
        string executable,
        TimeSpan? timeout = null,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable))
            throw new SensorException($"Arca SMU CLI not found: {_executable}");
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        if (_timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _dotnetRoot = dotnetRoot;
    }

    public async Task<VoltageSensor> ReadSensorAsync(
        CancellationToken cancellationToken)
    {
        CommandResult result;
        try
        {
            result = await ProcessRunner.RunAsync(
                _executable,
                ["--get-vcore"],
                _timeout,
                cancellationToken,
                _dotnetRoot);
        }
        catch (BackendException exception)
        {
            throw new SensorException(
                $"Arca SMU Vcore detection failed: {exception.Message}",
                exception);
        }
        if (!string.IsNullOrEmpty(result.StandardError))
            throw new SensorException(
                "Arca SMU emitted unexpected diagnostic output while reading Vcore.");
        return CreateSensor(SmuVcoreProtocol.ParseCurrentVoltage(
            result.StandardOutput));
    }

    internal static VoltageSensor CreateSensor(double voltage) =>
        new(
            SensorId,
            "AMD Ryzen SMU",
            "Vcore",
            "Voltage",
            voltage,
            "arca_smu")
        {
            HardwareId = HardwareId,
            HardwareType = "Cpu",
            UpdateSequence = 0,
            VoltageCandidate = true,
        };
}

public sealed class SmuVcoreVoltageProvider : IVoltageProvider
{
    private readonly string _executable;
    private readonly int _intervalMilliseconds;
    private readonly TimeSpan _staleAfter;
    private readonly int _maximumConsecutiveFailures;
    private readonly string? _dotnetRoot;
    private readonly SmuVcoreClient _client;
    private readonly SmuVcoreStreamTracker _streamTracker;
    private Channel<string?> _lines = CreateChannel();
    private Process? _process;
    private Task? _readerTask;
    private Task<string>? _stderrTask;
    private bool _initialized;
    private int _consecutiveFailures;
    private double? _lastVoltage;

    public SmuVcoreVoltageProvider(
        string executable,
        int intervalMilliseconds = 150,
        TimeSpan? staleAfter = null,
        int maximumConsecutiveFailures = 3,
        string? dotnetRoot = null)
    {
        if (intervalMilliseconds is < 50 or > 60_000)
            throw new ArgumentOutOfRangeException(nameof(intervalMilliseconds));
        ArgumentOutOfRangeException.ThrowIfLessThan(
            maximumConsecutiveFailures,
            1);
        if (staleAfter is { } stale && stale <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(staleAfter));
        _executable = Path.GetFullPath(executable);
        _intervalMilliseconds = intervalMilliseconds;
        _staleAfter = staleAfter ?? TimeSpan.FromSeconds(3);
        _maximumConsecutiveFailures = maximumConsecutiveFailures;
        _dotnetRoot = dotnetRoot;
        _client = new SmuVcoreClient(_executable, dotnetRoot: dotnetRoot);
        _streamTracker = new SmuVcoreStreamTracker(maximumConsecutiveFailures);
    }

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _initialized = true;
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
        CancellationToken cancellationToken) =>
        [await _client.ReadSensorAsync(cancellationToken)];

    public async Task SelectSensorAsync(
        string sensorId,
        CancellationToken cancellationToken)
    {
        if (!_initialized)
            throw new SensorException("SMU Vcore provider is not initialized.");
        if (!string.Equals(
                sensorId,
                SmuVcoreClient.SensorId,
                StringComparison.Ordinal))
        {
            throw new SensorException("The selected sensor is not the SMU Vcore source.");
        }

        await CloseStreamAsync();
        _consecutiveFailures = 0;
        _streamTracker.Reset();
        _lastVoltage = null;
        _lines = CreateChannel();
        var startInfo = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "--stream-vcore",
                "--interval-ms",
                _intervalMilliseconds.ToString(CultureInfo.InvariantCulture),
            ],
            _dotnetRoot);
        _process = new Process { StartInfo = startInfo };
        try
        {
            if (!_process.Start())
                throw new SensorException("Could not start the Arca SMU Vcore stream.");
        }
        catch (Exception exception) when (exception is not SensorException)
        {
            _process.Dispose();
            _process = null;
            throw new SensorException(
                $"Could not start the Arca SMU Vcore stream: {exception.Message}",
                exception);
        }

        var process = _process;
        _stderrTask = process.StandardError.ReadToEndAsync(
            CancellationToken.None);
        _readerTask = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardOutput.ReadLineAsync(
                           CancellationToken.None) is { } line)
                {
                    await _lines.Writer.WriteAsync(line);
                }
            }
            finally
            {
                _lines.Writer.TryWrite(null);
            }
        }, CancellationToken.None);
        if (cancellationToken.IsCancellationRequested)
        {
            await CloseStreamAsync();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    public async Task<VoltageSample> ReadVoltageAsync(
        CancellationToken cancellationToken)
    {
        if (_process is null)
            throw new SensorException("No SMU Vcore stream is active.");

        while (_consecutiveFailures < _maximumConsecutiveFailures)
        {
            using var staleSource = new CancellationTokenSource(_staleAfter);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                staleSource.Token);
            string? line;
            try
            {
                line = await _lines.Reader.ReadAsync(linked.Token);
            }
            catch (OperationCanceledException) when (
                staleSource.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                throw new SensorException(
                    $"No Arca SMU Vcore sample was received for " +
                    $"{_staleAfter.TotalSeconds:G} seconds.");
            }

            if (line is null)
                throw await CreateUnexpectedExitExceptionAsync(cancellationToken);
            SmuVcoreStreamReading reading;
            try
            {
                reading = SmuVcoreProtocol.ParseStreamReading(line);
            }
            catch (SensorException) when (
                ++_consecutiveFailures < _maximumConsecutiveFailures)
            {
                continue;
            }

            if (!_streamTracker.TryAdvance(reading))
                continue;

            _consecutiveFailures = 0;
            var valueChanged =
                _lastVoltage is null || reading.VoltageV != _lastVoltage;
            _lastVoltage = reading.VoltageV;
            return new VoltageSample(
                checked(reading.ElapsedMilliseconds * 1_000_000),
                reading.WallTimeUtc,
                reading.VoltageV,
                SmuVcoreClient.SensorId,
                "arca_smu")
            {
                Sequence = checked(reading.Sequence + 1),
                UpdateSequence = checked(reading.Sequence + 1),
                ValueChanged = valueChanged,
            };
        }
        throw new SensorException("Arca SMU Vcore streaming failed repeatedly.");
    }

    public Task<long> PrepareMeasurementWindowAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long discarded = 0;
        while (_lines.Reader.TryRead(out var line))
        {
            if (line is null)
            {
                _lines.Writer.TryWrite(null);
                break;
            }
            var reading = SmuVcoreProtocol.ParseStreamReading(line);
            discarded++;
            if (!_streamTracker.TryAdvance(reading))
                continue;
            _lastVoltage = reading.VoltageV;
        }
        return Task.FromResult(discarded);
    }

    public async ValueTask DisposeAsync() => await CloseStreamAsync();

    private async Task<SensorException> CreateUnexpectedExitExceptionAsync(
        CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is not null && !process.HasExited)
            await process.WaitForExitAsync(cancellationToken);
        var stderr = _stderrTask is null
            ? ""
            : (await _stderrTask).Trim();
        var suffix = string.IsNullOrWhiteSpace(stderr)
            ? "."
            : $": {stderr}";
        return new SensorException(
            $"Arca SMU Vcore stream exited unexpectedly" +
            (process is null ? suffix : $" with code {process.ExitCode}{suffix}"));
    }

    private async Task CloseStreamAsync()
    {
        var process = _process;
        _process = null;
        if (process is not null)
        {
            ProcessRunner.TryKill(process);
            try
            {
                await process.WaitForExitAsync();
            }
            catch (InvalidOperationException)
            {
            }
            process.Dispose();
        }
        if (_readerTask is not null)
        {
            await _readerTask;
            _readerTask = null;
        }
        if (_stderrTask is not null)
        {
            await _stderrTask;
            _stderrTask = null;
        }
    }

    private static Channel<string?> CreateChannel() =>
        Channel.CreateUnbounded<string?>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
}
