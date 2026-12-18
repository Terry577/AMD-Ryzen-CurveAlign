// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.Infrastructure.Sensors;

internal static class ArcaSystemTelemetryProtocol
{
    internal const string Kind = "system-telemetry";
    internal const int SchemaVersion = 2;
    internal const string TemperatureSource = "tctl-tdie";
    internal const string PackagePowerSource = "amd-rapl-package-energy";
    internal const int MaximumLineLength = 131_072;

    private static readonly string[] PropertyNames =
    [
        "kind",
        "schemaVersion",
        "sequence",
        "elapsedMilliseconds",
        "timestampUtc",
        "measurementIntervalMilliseconds",
        "acquisitionDurationMilliseconds",
        "vcoreVolts",
        "cpuTemperatureCelsius",
        "temperatureSource",
        "packagePowerWatts",
        "packagePowerSource",
        "targets",
    ];

    private static readonly string[] TargetPropertyNames =
    [
        "group",
        "processor",
        "aperfDelta",
        "mperfDelta",
        "measurementIntervalMilliseconds",
        "effectiveMhz",
    ];

    internal static SystemTelemetrySample Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || line.Length > MaximumLineLength)
            throw InvalidSample();

        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 6,
            });
            var root = document.RootElement;
            RequireObjectProperties(root, PropertyNames);
            if (!TryGetExactString(root, "kind", out var kind) ||
                !string.Equals(kind, Kind, StringComparison.Ordinal) ||
                !TryGetExactInt32(root, "schemaVersion", out var schemaVersion) ||
                schemaVersion != SchemaVersion ||
                !TryGetExactInt64(root, "sequence", out var sequence) ||
                sequence < 0 ||
                !TryGetExactInt64(root, "elapsedMilliseconds", out var elapsed) ||
                elapsed < 0 ||
                !TryGetUtcTimestamp(root, "timestampUtc", out var timestamp) ||
                !TryGetExactInt32(
                    root,
                    "measurementIntervalMilliseconds",
                    out var measurementInterval) ||
                measurementInterval is < 1 or >= 1_500 ||
                !TryGetExactInt32(
                    root,
                    "acquisitionDurationMilliseconds",
                    out var acquisitionDuration) ||
                acquisitionDuration is < 1 or > 250 ||
                !TryGetFiniteDouble(root, "vcoreVolts", out var vcore) ||
                vcore is <= 0 or > 2.0 ||
                !TryGetFiniteDouble(root, "cpuTemperatureCelsius", out var temperature) ||
                temperature is < -50 or > 150 ||
                !TryGetExactString(root, "temperatureSource", out var temperatureSource) ||
                !string.Equals(temperatureSource, TemperatureSource, StringComparison.Ordinal) ||
                !TryGetFiniteDouble(root, "packagePowerWatts", out var packagePower) ||
                packagePower is < 0 or > 2_000 ||
                !TryGetExactString(root, "packagePowerSource", out var packagePowerSource) ||
                !string.Equals(packagePowerSource, PackagePowerSource, StringComparison.Ordinal))
            {
                throw InvalidSample();
            }

            var targetsElement = root.GetProperty("targets");
            if (targetsElement.ValueKind != JsonValueKind.Array ||
                targetsElement.GetArrayLength() is < 1 or > 256)
            {
                throw InvalidSample();
            }
            var targets = new List<SystemTelemetryTargetSample>(
                targetsElement.GetArrayLength());
            ProcessorCoordinate? previous = null;
            foreach (var element in targetsElement.EnumerateArray())
            {
                RequireObjectProperties(element, TargetPropertyNames);
                if (!TryGetExactInt32(element, "group", out var groupValue) ||
                    groupValue is < 0 or > ushort.MaxValue ||
                    !TryGetExactInt32(element, "processor", out var processorValue) ||
                    processorValue is < 0 or > 63 ||
                    !TryGetExactUInt64(element, "aperfDelta", out var aperfDelta) ||
                    !TryGetExactUInt64(element, "mperfDelta", out var mperfDelta) ||
                    !TryGetExactInt32(
                        element,
                        "measurementIntervalMilliseconds",
                        out var targetInterval) ||
                    targetInterval is < 1 or >= 1_500 ||
                    Math.Abs(targetInterval - measurementInterval) > 251 ||
                    !TryGetFiniteDouble(element, "effectiveMhz", out var effectiveMhz) ||
                    effectiveMhz is < 0 or > 10_000)
                {
                    throw InvalidSample();
                }
                var coordinate = new ProcessorCoordinate(
                    checked((ushort)groupValue),
                    checked((byte)processorValue));
                if (previous is { } prior && Compare(prior, coordinate) >= 0)
                    throw InvalidSample();
                previous = coordinate;
                targets.Add(new SystemTelemetryTargetSample(
                    coordinate.Group,
                    coordinate.Processor,
                    aperfDelta,
                    mperfDelta,
                    targetInterval,
                    effectiveMhz));
            }

            return new SystemTelemetrySample(
                sequence,
                elapsed,
                timestamp,
                measurementInterval,
                acquisitionDuration,
                vcore,
                temperature,
                temperatureSource,
                packagePower,
                packagePowerSource,
                targets);
        }
        catch (SensorException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is JsonException or InvalidOperationException or
            FormatException or OverflowException)
        {
            throw InvalidSample(exception);
        }
    }

    private static void RequireObjectProperties(JsonElement element, string[] expected)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw InvalidSample();
        var index = 0;
        foreach (var property in element.EnumerateObject())
        {
            if (index >= expected.Length ||
                !string.Equals(property.Name, expected[index], StringComparison.Ordinal))
            {
                throw InvalidSample();
            }
            index++;
        }
        if (index != expected.Length)
            throw InvalidSample();
    }

    private static bool TryGetExactString(
        JsonElement root,
        string name,
        out string value)
    {
        var property = root.GetProperty(name);
        if (property.ValueKind == JsonValueKind.String && property.GetString() is { } text)
        {
            value = text;
            return true;
        }
        value = "";
        return false;
    }

    private static bool TryGetExactInt32(JsonElement root, string name, out int value)
    {
        value = 0;
        var property = root.GetProperty(name);
        return property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out value);
    }

    private static bool TryGetExactInt64(JsonElement root, string name, out long value)
    {
        value = 0;
        var property = root.GetProperty(name);
        return property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out value);
    }

    private static bool TryGetExactUInt64(JsonElement root, string name, out ulong value)
    {
        value = 0;
        var property = root.GetProperty(name);
        return property.ValueKind == JsonValueKind.Number && property.TryGetUInt64(out value);
    }

    private static bool TryGetFiniteDouble(JsonElement root, string name, out double value)
    {
        value = 0;
        var property = root.GetProperty(name);
        return property.ValueKind == JsonValueKind.Number &&
               property.TryGetDouble(out value) &&
               double.IsFinite(value);
    }

    private static bool TryGetUtcTimestamp(
        JsonElement root,
        string name,
        out DateTimeOffset value)
    {
        value = default;
        return TryGetExactString(root, name, out var text) &&
               text.EndsWith("+00:00", StringComparison.Ordinal) &&
               DateTimeOffset.TryParseExact(
                   text,
                   "O",
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out value) &&
               value.Offset == TimeSpan.Zero;
    }

    private static int Compare(ProcessorCoordinate left, ProcessorCoordinate right)
    {
        var group = left.Group.CompareTo(right.Group);
        return group != 0 ? group : left.Processor.CompareTo(right.Processor);
    }

    private static SensorException InvalidSample(Exception? inner = null) =>
        new("Arca SMU returned an invalid --stream-system-telemetry sample.", inner);
}

internal sealed class ArcaSystemTelemetryTracker
{
    private long? _lastSequence;
    private long? _lastElapsed;

    internal void Advance(SystemTelemetrySample sample)
    {
        var expected = _lastSequence is null ? 0 : checked(_lastSequence.Value + 1);
        if (sample.Sequence != expected ||
            (_lastElapsed is not null && sample.ElapsedMilliseconds <= _lastElapsed))
        {
            throw new SensorException("Arca SMU system telemetry ordering is invalid.");
        }
        _lastSequence = sample.Sequence;
        _lastElapsed = sample.ElapsedMilliseconds;
    }
}

public sealed class ArcaSystemTelemetryProvider : IAsyncDisposable
{
    public const int StreamIntervalMilliseconds = 500;
    private const int MaximumDiagnosticLength = 4096;
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);
    private readonly string _executable;
    private readonly string? _dotnetRoot;
    private readonly string _targetArgument;
    private readonly ProcessorCoordinate[] _expectedTargets;
    private readonly ArcaSystemTelemetryTracker _tracker = new();
    private readonly object _disposeGate = new();
    private Channel<string?> _lines = CreateChannel();
    private Process? _process;
    private WindowsJobObject? _job;
    private CancellationTokenSource? _ioCancellation;
    private Task? _readerTask;
    private Task<string>? _stderrTask;
    private int _started;
    private int _disposed;
    private Task? _disposeTask;

    public ArcaSystemTelemetryProvider(
        string executable,
        IReadOnlyCollection<ProcessorCoordinate> targets,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!string.Equals(Path.GetExtension(_executable), ".exe", StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(_executable))
        {
            throw new SensorException($"Arca SMU CLI not found: {_executable}");
        }
        ArgumentNullException.ThrowIfNull(targets);
        var canonicalTargets = targets
            .OrderBy(target => target.Group)
            .ThenBy(target => target.Processor)
            .ToArray();
        if (canonicalTargets.Length is < 1 or > 256 ||
            canonicalTargets.Distinct().Count() != canonicalTargets.Length ||
            canonicalTargets.Any(target => target.Processor > 63))
        {
            throw new SensorException("The Arca SMU telemetry target set is invalid.");
        }
        _targetArgument = string.Join(
            ',',
            canonicalTargets.Select(target =>
                $"{target.Group.ToString(CultureInfo.InvariantCulture)}:" +
                target.Processor.ToString(CultureInfo.InvariantCulture)));
        _expectedTargets = canonicalTargets;
        _dotnetRoot = dotnetRoot;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("The Arca system telemetry stream is already started.");
        _lines = CreateChannel();
        var startInfo = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "--stream-system-telemetry",
                "--interval-ms",
                StreamIntervalMilliseconds.ToString(CultureInfo.InvariantCulture),
                "--targets",
                _targetArgument,
            ],
            _dotnetRoot);
        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
                throw new SensorException("Could not start the Arca SMU system telemetry stream.");
            _job = WindowsJobObject.CreateAndAssign(process);
        }
        catch (Exception exception)
        {
            ProcessRunner.TryKill(process);
            _job?.Dispose();
            _job = null;
            process.Dispose();
            if (exception is SensorException)
                throw;
            throw new SensorException(
                "Could not start the Arca SMU system telemetry stream: " + exception.Message,
                exception);
        }
        _process = process;
        _ioCancellation = new CancellationTokenSource();
        _stderrTask = ReadStandardErrorBoundedAsync(process, _ioCancellation.Token);
        _readerTask = ReadStandardOutputAsync(process, _ioCancellation.Token);
        if (cancellationToken.IsCancellationRequested)
        {
            ProcessRunner.TryKill(process);
            cancellationToken.ThrowIfCancellationRequested();
        }
        return Task.CompletedTask;
    }

    public async Task<SystemTelemetrySample> ReadAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_process is null)
            throw new SensorException("No Arca SMU system telemetry stream is active.");
        using var staleSource = new CancellationTokenSource(StaleAfter);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            staleSource.Token);
        string? line;
        try
        {
            line = await _lines.Reader.ReadAsync(linked.Token);
        }
        catch (ChannelClosedException exception)
        {
            if (exception.InnerException is SensorException sensorException)
                throw sensorException;
            throw await CreateUnexpectedExitExceptionAsync();
        }
        catch (OperationCanceledException) when (
            staleSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new SensorException("No Arca SMU system telemetry sample arrived within 1.5 seconds.");
        }
        if (line is null)
            throw await CreateUnexpectedExitExceptionAsync();
        var sample = ArcaSystemTelemetryProtocol.Parse(line);
        if (sample.Targets.Count != _expectedTargets.Length ||
            sample.Targets.Select(target =>
                    new ProcessorCoordinate(target.Group, target.Processor))
                .Where((target, index) => target != _expectedTargets[index])
                .Any())
        {
            throw new SensorException(
                "Arca SMU system telemetry targets do not match the requested live topology.");
        }
        _tracker.Advance(sample);
        return sample;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
            return new ValueTask(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        Interlocked.Exchange(ref _disposed, 1);
        var process = _process;
        _process = null;
        var ioCancellation = _ioCancellation;
        _ioCancellation = null;
        ioCancellation?.Cancel();
        Exception? cleanupError = null;
        if (process is not null)
        {
            ProcessRunner.TryKill(process);
            try
            {
                _job?.Dispose();
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
            _job = null;
            try
            {
                await WaitForExitBoundedAsync(process);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException or Win32Exception or SensorException)
            {
                cleanupError ??= exception;
            }
        }
        else
        {
            try
            {
                _job?.Dispose();
            }
            catch (Exception exception)
            {
                cleanupError = exception;
            }
            _job = null;
        }
        foreach (var task in new[] { _readerTask, _stderrTask })
        {
            if (task is null)
                continue;
            try
            {
                await task.WaitAsync(CleanupTimeout);
            }
            catch (OperationCanceledException) when (ioCancellation?.IsCancellationRequested == true)
            {
            }
            catch (Exception exception)
            {
                cleanupError ??= exception;
            }
        }
        _readerTask = null;
        _stderrTask = null;
        ioCancellation?.Dispose();
        process?.Dispose();
        if (cleanupError is not null)
        {
            throw new SensorException(
                "The Arca SMU system telemetry process did not cleanly terminate.",
                cleanupError);
        }
    }

    private async Task<SensorException> CreateUnexpectedExitExceptionAsync()
    {
        var process = _process;
        if (process is not null)
        {
            ProcessRunner.TryKill(process);
            try
            {
                _job?.Dispose();
            }
            finally
            {
                _job = null;
            }
            await WaitForExitBoundedAsync(process);
        }
        var diagnostics = _stderrTask is null
            ? ""
            : (await _stderrTask.WaitAsync(CleanupTimeout)).Trim();
        var exitCode = process is null || !process.HasExited
            ? "unknown"
            : process.ExitCode.ToString(CultureInfo.InvariantCulture);
        return new SensorException(
            diagnostics.Length == 0
                ? $"Arca SMU system telemetry exited with code {exitCode}."
                : $"Arca SMU system telemetry exited with code {exitCode}: {diagnostics}");
    }

    private static async Task WaitForExitBoundedAsync(Process process)
    {
        if (process.HasExited)
            return;
        using var timeout = new CancellationTokenSource(CleanupTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new SensorException("The Arca SMU system telemetry process could not be terminated.");
        }
    }

    private async Task ReadStandardOutputAsync(
        Process process,
        CancellationToken cancellationToken)
    {
        Exception? failure = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (!_lines.Writer.TryWrite(line))
                    throw new SensorException(
                        "Arca SMU system telemetry overran the bounded client buffer.");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            _lines.Writer.TryComplete(failure);
        }
    }

    private static async Task<string> ReadStandardErrorBoundedAsync(
        Process process,
        CancellationToken cancellationToken)
    {
        var diagnostics = new StringBuilder();
        var buffer = new char[512];
        int count;
        try
        {
            while ((count = await process.StandardError.ReadAsync(buffer, cancellationToken)) != 0)
            {
                var remaining = MaximumDiagnosticLength - diagnostics.Length;
                if (remaining > 0)
                    diagnostics.Append(buffer, 0, Math.Min(remaining, count));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        return diagnostics.ToString();
    }

    private static Channel<string?> CreateChannel() =>
        Channel.CreateBounded<string?>(new BoundedChannelOptions(8)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
}
