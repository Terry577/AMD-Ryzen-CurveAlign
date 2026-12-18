// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Sensors;

public static class SensorProtocol
{
    public static VoltageSensor ParseSensor(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            ThrowIfError(root);
            if (Text(root, "kind") != "sensor")
                throw new SensorException("Sensor Helper emitted an incomplete sensor description.");
            double? currentValue = null;
            if (root.TryGetProperty("value", out var value) &&
                value.ValueKind != JsonValueKind.Null)
            {
                if (value.ValueKind != JsonValueKind.Number ||
                    !value.TryGetDouble(out var parsedValue) ||
                    !double.IsFinite(parsedValue))
                    throw new SensorException("Sensor Helper emitted an invalid sensor value.");
                currentValue = parsedValue;
            }
            return new VoltageSensor(
                RequiredText(root, "sensor_id"),
                RequiredText(root, "hardware_name"),
                RequiredText(root, "sensor_name"),
                RequiredText(root, "sensor_type"),
                currentValue,
                "sensor_helper")
            {
                HardwareId = RequiredText(root, "hardware_id"),
                HardwareType = RequiredText(root, "hardware_type"),
                UpdateSequence = RequiredInt64(root, "update_sequence"),
                VoltageCandidate = RequiredBoolean(root, "voltage_candidate"),
            };
        }
        catch (Exception exception) when (
            exception is JsonException or InvalidOperationException or
            FormatException or OverflowException)
        {
            throw new SensorException("Sensor Helper emitted invalid JSON.", exception);
        }
    }

    public static VoltageSample ParseVoltage(string line, string sensorId)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            ThrowIfError(root);
            if (Text(root, "kind") != "voltage")
                throw new SensorException("Sensor Helper emitted an incomplete voltage reading.");
            var receivedSensorId = RequiredText(root, "sensor_id");
            if (!string.Equals(receivedSensorId, sensorId, StringComparison.Ordinal))
                throw new SensorException(
                    $"Sensor Helper returned {receivedSensorId} while {sensorId} was selected.");
            var timestamp = RequiredInt64(root, "timestamp_ns");
            var sequence = RequiredInt64(root, "sequence");
            var updateSequence = RequiredInt64(root, "update_sequence");
            var voltage = RequiredDouble(root, "voltage_v");
            var valueChanged = RequiredBoolean(root, "value_changed");
            if (timestamp < 0 || sequence < 1 || updateSequence < 0)
                throw new SensorException("Sensor Helper emitted invalid sequence metadata.");
            if (!double.IsFinite(voltage) || voltage <= 0)
                throw new SensorException("Sensor Helper emitted an invalid voltage.");
            var wallTimeText = RequiredText(root, "wall_time_utc");
            if (!HasExplicitTimeZone(wallTimeText))
                throw new SensorException("Sensor Helper wall timestamp must include a timezone.");
            if (!DateTimeOffset.TryParse(
                    wallTimeText,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var wallTime))
                throw new SensorException("Sensor Helper emitted an invalid wall timestamp.");
            return new VoltageSample(
                timestamp,
                wallTime.ToUniversalTime(),
                voltage,
                sensorId,
                "sensor_helper")
            {
                Sequence = sequence,
                UpdateSequence = updateSequence,
                ValueChanged = valueChanged,
            };
        }
        catch (Exception exception) when (
            exception is JsonException or InvalidOperationException or
            FormatException or OverflowException)
        {
            throw new SensorException("Sensor Helper emitted invalid voltage JSON.", exception);
        }
    }

    private static void ThrowIfError(JsonElement root)
    {
        if (Text(root, "kind") == "error")
            throw new SensorException(
                root.TryGetProperty("message", out var message)
                    ? message.GetString() ?? "Sensor Helper error."
                    : "Sensor Helper error.");
    }

    private static string RequiredText(JsonElement root, string name)
    {
        var value = Text(root, name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new SensorException($"Sensor Helper omitted {name}.")
            : value;
    }

    private static long RequiredInt64(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt64(out var result))
            throw new SensorException($"Sensor Helper omitted {name}.");
        return result;
    }

    private static double RequiredDouble(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetDouble(out var result))
            throw new SensorException($"Sensor Helper omitted {name}.");
        return result;
    }

    private static bool RequiredBoolean(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) ||
            value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new SensorException($"Sensor Helper omitted {name}.");
        return value.GetBoolean();
    }

    private static bool HasExplicitTimeZone(string value)
    {
        if (value.EndsWith('Z') || value.EndsWith('z'))
            return true;
        if (value.Length < 6)
            return false;
        var offset = value[^6..];
        return (offset[0] is '+' or '-') &&
               char.IsDigit(offset[1]) &&
               char.IsDigit(offset[2]) &&
               offset[3] == ':' &&
               char.IsDigit(offset[4]) &&
               char.IsDigit(offset[5]);
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

public sealed class SensorHelperClient
{
    private readonly string _executable;
    private readonly TimeSpan _timeout;
    private readonly string? _dotnetRoot;

    public SensorHelperClient(
        string executable,
        TimeSpan? timeout = null,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable))
            throw new SensorException($"Sensor Helper not found: {_executable}");
        _timeout = timeout ?? TimeSpan.FromSeconds(10);
        if (_timeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _dotnetRoot = dotnetRoot;
    }

    public async Task<IReadOnlyList<VoltageSensor>> EnumerateAsync(
        CancellationToken cancellationToken)
    {
        CommandResult result;
        try
        {
            result = await ProcessRunner.RunAsync(
                _executable,
                ["enumerate"],
                _timeout,
                cancellationToken,
                _dotnetRoot);
        }
        catch (BackendException exception)
        {
            throw new SensorException($"Sensor Helper enumeration failed: {exception.Message}", exception);
        }
        var sensors = result.StandardOutput
            .ReplaceLineEndings("\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(SensorProtocol.ParseSensor)
            .Where(sensor => sensor.SensorType.Equals("Voltage", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (sensors.Select(sensor => sensor.SensorId).Distinct().Count() != sensors.Length)
            throw new SensorException("Sensor Helper returned duplicate sensor identifiers.");
        return sensors;
    }
}

public sealed class SensorHelperVoltageProvider : IVoltageProvider
{
    private readonly string _executable;
    private readonly int _intervalMilliseconds;
    private readonly TimeSpan _staleAfter;
    private readonly int _maximumConsecutiveFailures;
    private readonly SensorHelperClient _client;
    private readonly string? _dotnetRoot;
    private Channel<string?> _lines = CreateChannel();
    private Process? _process;
    private Task? _readerTask;
    private bool _initialized;
    private string? _sensorId;
    private int _consecutiveFailures;
    private long? _lastTimestamp;
    private long? _lastSequence;
    private long? _lastUpdateSequence;

    public SensorHelperVoltageProvider(
        string executable,
        int intervalMilliseconds = 150,
        TimeSpan? staleAfter = null,
        int maximumConsecutiveFailures = 3,
        string? dotnetRoot = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(intervalMilliseconds, 10);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumConsecutiveFailures, 1);
        if (staleAfter is { } stale && stale <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(staleAfter));
        _executable = Path.GetFullPath(executable);
        _intervalMilliseconds = intervalMilliseconds;
        _staleAfter = staleAfter ?? TimeSpan.FromSeconds(3);
        _maximumConsecutiveFailures = maximumConsecutiveFailures;
        _dotnetRoot = dotnetRoot;
        _client = new SensorHelperClient(_executable, dotnetRoot: dotnetRoot);
    }

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _initialized = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
        CancellationToken cancellationToken) =>
        _client.EnumerateAsync(cancellationToken);

    public async Task SelectSensorAsync(string sensorId, CancellationToken cancellationToken)
    {
        if (!_initialized)
            throw new SensorException("Sensor provider is not initialized.");
        if (string.IsNullOrWhiteSpace(sensorId))
            throw new SensorException("A voltage sensor must be selected.");
        await CloseStreamAsync();
        _sensorId = sensorId;
        _consecutiveFailures = 0;
        _lastTimestamp = null;
        _lastSequence = null;
        _lastUpdateSequence = null;
        _lines = CreateChannel();
        var startInfo = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "stream",
                "--sensor-id", sensorId,
                "--interval-ms", _intervalMilliseconds.ToString(CultureInfo.InvariantCulture),
                "--duration-ms", "86400000",
            ],
            _dotnetRoot);
        _process = new Process { StartInfo = startInfo };
        try
        {
            if (!_process.Start())
                throw new SensorException("Could not start Sensor Helper.");
        }
        catch (Exception exception) when (exception is not SensorException)
        {
            _process.Dispose();
            _process = null;
            throw new SensorException($"Could not start Sensor Helper: {exception.Message}", exception);
        }
        var process = _process;
        _readerTask = Task.Run(async () =>
        {
            try
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                    await _lines.Writer.WriteAsync(line);
            }
            finally
            {
                _lines.Writer.TryWrite(null);
            }
        }, CancellationToken.None);
        cancellationToken.ThrowIfCancellationRequested();
    }

    public async Task<VoltageSample> ReadVoltageAsync(CancellationToken cancellationToken)
    {
        if (_process is null || _sensorId is null)
            throw new SensorException("No voltage sensor stream is active.");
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
                    $"No Sensor Helper sample was received for {_staleAfter.TotalSeconds:G} seconds.");
            }
            if (line is null)
            {
                var standardError = await _process.StandardError.ReadToEndAsync(cancellationToken);
                throw new SensorException(
                    "Sensor Helper exited unexpectedly" +
                    (string.IsNullOrWhiteSpace(standardError) ? "." : $": {standardError.Trim()}"));
            }
            try
            {
                var sample = SensorProtocol.ParseVoltage(line, _sensorId);
                ValidateSequence(sample);
                _consecutiveFailures = 0;
                return sample;
            }
            catch (SensorException) when (++_consecutiveFailures < _maximumConsecutiveFailures)
            {
            }
        }
        throw new SensorException("Sensor Helper failed repeatedly.");
    }

    public Task<long> PrepareMeasurementWindowAsync(CancellationToken cancellationToken)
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
            if (_sensorId is null)
                throw new SensorException("No voltage sensor stream is active.");
            ValidateSequence(SensorProtocol.ParseVoltage(line, _sensorId));
            discarded++;
        }
        return Task.FromResult(discarded);
    }

    public async ValueTask DisposeAsync()
    {
        await CloseStreamAsync();
        _initialized = false;
        _sensorId = null;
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
    }

    private static Channel<string?> CreateChannel() =>
        Channel.CreateUnbounded<string?>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });

    private void ValidateSequence(VoltageSample sample)
    {
        if (_lastTimestamp is not null &&
            sample.MonotonicNanoseconds <= _lastTimestamp)
            throw new SensorException("Sensor Helper timestamps did not increase.");
        if (_lastSequence is not null && sample.Sequence != _lastSequence + 1)
            throw new SensorException(
                $"Sensor Helper sequence jumped from {_lastSequence} to {sample.Sequence}.");
        if (_lastUpdateSequence is not null &&
            sample.UpdateSequence <= _lastUpdateSequence)
            throw new SensorException("Sensor Helper update sequence did not increase.");
        _lastTimestamp = sample.MonotonicNanoseconds;
        _lastSequence = sample.Sequence;
        _lastUpdateSequence = sample.UpdateSequence;
    }
}
