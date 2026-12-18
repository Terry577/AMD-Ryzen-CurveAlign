// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;
using CurveAlign.Infrastructure.Workload;

namespace CurveAlign.Infrastructure.Sensors;

internal static class ArcaHeavyWorkloadTelemetryProtocol
{
    internal const string Kind = "telemetry";
    internal const int SchemaVersion = 1;
    internal const string TemperatureSource = "tctl-tdie";
    internal const int MaximumLineLength = 4096;

    private static readonly string[] PropertyNames =
    [
        "kind",
        "schemaVersion",
        "sequence",
        "elapsedMilliseconds",
        "timestampUtc",
        "vcoreVolts",
        "cpuTemperatureCelsius",
        "temperatureSource",
    ];

    internal static HeavyWorkloadTelemetrySample Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line) ||
            line.Length > MaximumLineLength)
        {
            throw InvalidSample();
        }

        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 4,
            });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw InvalidSample();

            var propertyIndex = 0;
            foreach (var property in root.EnumerateObject())
            {
                if (propertyIndex >= PropertyNames.Length ||
                    !string.Equals(
                        property.Name,
                        PropertyNames[propertyIndex],
                        StringComparison.Ordinal))
                {
                    throw InvalidSample();
                }
                propertyIndex++;
            }
            if (propertyIndex != PropertyNames.Length)
                throw InvalidSample();

            if (!TryGetExactString(root, "kind", out var kind) ||
                !string.Equals(kind, Kind, StringComparison.Ordinal) ||
                !TryGetExactInt32(root, "schemaVersion", out var schemaVersion) ||
                schemaVersion != SchemaVersion ||
                !TryGetExactInt64(root, "sequence", out var sequence) ||
                sequence < 0 ||
                !TryGetExactInt64(
                    root,
                    "elapsedMilliseconds",
                    out var elapsedMilliseconds) ||
                elapsedMilliseconds < 0 ||
                !TryGetExactString(root, "timestampUtc", out var timestampText) ||
                !HasExplicitUtcOffset(timestampText) ||
                !DateTimeOffset.TryParseExact(
                    timestampText,
                    "O",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var timestampUtc) ||
                timestampUtc.Offset != TimeSpan.Zero ||
                !TryGetExactDouble(root, "vcoreVolts", out var vcoreVolts) ||
                !double.IsFinite(vcoreVolts) ||
                vcoreVolts is <= 0 or > 2.0 ||
                !TryGetExactDouble(
                    root,
                    "cpuTemperatureCelsius",
                    out var cpuTemperatureCelsius) ||
                !double.IsFinite(cpuTemperatureCelsius) ||
                cpuTemperatureCelsius is < -50.0 or > 150.0 ||
                !TryGetExactString(
                    root,
                    "temperatureSource",
                    out var temperatureSource) ||
                !string.Equals(
                    temperatureSource,
                    TemperatureSource,
                    StringComparison.Ordinal))
            {
                throw InvalidSample();
            }

            return new HeavyWorkloadTelemetrySample(
                sequence,
                elapsedMilliseconds,
                timestampUtc,
                vcoreVolts,
                cpuTemperatureCelsius,
                temperatureSource);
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

    private static bool TryGetExactString(
        JsonElement root,
        string propertyName,
        out string value)
    {
        var property = root.GetProperty(propertyName);
        if (property.ValueKind == JsonValueKind.String &&
            property.GetString() is { } text)
        {
            value = text;
            return true;
        }
        value = "";
        return false;
    }

    private static bool TryGetExactInt32(
        JsonElement root,
        string propertyName,
        out int value)
    {
        value = 0;
        var property = root.GetProperty(propertyName);
        return property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt32(out value);
    }

    private static bool TryGetExactInt64(
        JsonElement root,
        string propertyName,
        out long value)
    {
        value = 0;
        var property = root.GetProperty(propertyName);
        return property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt64(out value);
    }

    private static bool TryGetExactDouble(
        JsonElement root,
        string propertyName,
        out double value)
    {
        value = 0;
        var property = root.GetProperty(propertyName);
        return property.ValueKind == JsonValueKind.Number &&
               property.TryGetDouble(out value);
    }

    private static bool HasExplicitUtcOffset(string value) =>
        value.Length >= 6 &&
        value.EndsWith("+00:00", StringComparison.Ordinal);

    private static SensorException InvalidSample(Exception? inner = null) =>
        new(
            "Arca SMU returned an invalid --stream-telemetry sample.",
            inner);
}

internal sealed class ArcaHeavyWorkloadTelemetryTracker
{
    private long? _lastSequence;
    private long? _lastElapsedMilliseconds;

    internal void Advance(HeavyWorkloadTelemetrySample sample)
    {
        var expectedSequence = _lastSequence is null
            ? 0
            : checked(_lastSequence.Value + 1);
        if (sample.Sequence != expectedSequence)
        {
            throw new SensorException(
                $"Arca SMU telemetry sequence expected {expectedSequence} " +
                $"but received {sample.Sequence}.");
        }
        if (_lastElapsedMilliseconds is not null &&
            sample.ElapsedMilliseconds <= _lastElapsedMilliseconds.Value)
        {
            throw new SensorException(
                "Arca SMU telemetry elapsed time did not increase.");
        }
        _lastSequence = sample.Sequence;
        _lastElapsedMilliseconds = sample.ElapsedMilliseconds;
    }

    internal void Reset()
    {
        _lastSequence = null;
        _lastElapsedMilliseconds = null;
    }
}

public sealed class ArcaHeavyWorkloadTelemetryProvider
    : IHeavyWorkloadTelemetryProvider
{
    public const int StreamIntervalMilliseconds = 500;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(1.5);
    internal static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    private const int MaximumDiagnosticLength = 4096;
    private readonly string _executable;
    private readonly string? _dotnetRoot;
    private readonly ArcaHeavyWorkloadTelemetryTracker _tracker = new();
    private Channel<string?> _lines = CreateChannel();
    private Process? _process;
    private WindowsJobObject? _job;
    private Task? _readerTask;
    private Task<string>? _stderrTask;
    private int _started;
    private int _disposed;

    public ArcaHeavyWorkloadTelemetryProvider(
        string executable,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!string.Equals(
                Path.GetExtension(_executable),
                ".exe",
                StringComparison.OrdinalIgnoreCase) ||
            !File.Exists(_executable))
        {
            throw new SensorException(
                $"Arca SMU CLI not found: {_executable}");
        }
        _dotnetRoot = dotnetRoot;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _disposed) != 0,
            this);
        cancellationToken.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException(
                "The Arca SMU telemetry stream is already started.");
        }

        _tracker.Reset();
        _lines = CreateChannel();
        var startInfo = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "--stream-telemetry",
                "--interval-ms",
                StreamIntervalMilliseconds.ToString(CultureInfo.InvariantCulture),
            ],
            _dotnetRoot);
        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new SensorException(
                    "Could not start the Arca SMU telemetry stream.");
            }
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
                $"Could not start the Arca SMU telemetry stream: " +
                exception.Message,
                exception);
        }

        _process = process;
        _stderrTask = ReadStandardErrorBoundedAsync(process);
        _readerTask = ReadStandardOutputAsync(process);
        if (cancellationToken.IsCancellationRequested)
        {
            ProcessRunner.TryKill(process);
            cancellationToken.ThrowIfCancellationRequested();
        }
        return Task.CompletedTask;
    }

    public async Task<HeavyWorkloadTelemetrySample> ReadAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(
            Volatile.Read(ref _disposed) != 0,
            this);
        if (_process is null)
        {
            throw new SensorException(
                "No Arca SMU telemetry stream is active.");
        }

        using var staleSource = new CancellationTokenSource(StaleAfter);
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
                "No Arca SMU telemetry sample was received for 1.5 seconds.");
        }

        if (line is null)
            throw await CreateUnexpectedExitExceptionAsync();
        var sample = ArcaHeavyWorkloadTelemetryProtocol.Parse(line);
        _tracker.Advance(sample);
        return sample;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        var process = _process;
        _process = null;
        Exception? cleanupError = null;
        if (process is not null)
        {
            ProcessRunner.TryKill(process);
            _job?.Dispose();
            _job = null;
            try
            {
                await WaitForExitBoundedAsync(process);
            }
            catch (Exception exception) when (
                exception is InvalidOperationException or SensorException)
            {
                cleanupError = exception;
            }
        }
        else
        {
            _job?.Dispose();
            _job = null;
        }
        if (_readerTask is not null)
        {
            try
            {
                await _readerTask.WaitAsync(CleanupTimeout);
            }
            catch (Exception exception) when (
                exception is TimeoutException or IOException)
            {
                cleanupError ??= exception;
            }
            _readerTask = null;
        }
        if (_stderrTask is not null)
        {
            try
            {
                await _stderrTask.WaitAsync(CleanupTimeout);
            }
            catch (Exception exception) when (
                exception is TimeoutException or IOException)
            {
                cleanupError ??= exception;
            }
            _stderrTask = null;
        }
        process?.Dispose();
        if (cleanupError is not null)
        {
            throw new SensorException(
                "The Arca SMU telemetry process did not cleanly terminate.",
                cleanupError);
        }
    }

    private async Task<SensorException> CreateUnexpectedExitExceptionAsync()
    {
        var process = _process;
        if (process is not null)
        {
            ProcessRunner.TryKill(process);
            _job?.Dispose();
            _job = null;
            await WaitForExitBoundedAsync(process);
        }
        var diagnostics = "";
        if (_stderrTask is not null)
        {
            try
            {
                diagnostics = (await _stderrTask.WaitAsync(CleanupTimeout))
                    .Trim();
            }
            catch (TimeoutException)
            {
                diagnostics = "stderr did not close after termination";
            }
        }
        var exitCode = process is null || !process.HasExited
            ? "unknown"
            : process.ExitCode.ToString(CultureInfo.InvariantCulture);
        var suffix = diagnostics.Length == 0 ? "." : $": {diagnostics}";
        return new SensorException(
            $"Arca SMU telemetry stream exited with code {exitCode}{suffix}");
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
            throw new SensorException(
                "The Arca SMU telemetry process could not be terminated " +
                $"within {CleanupTimeout.TotalSeconds:G} seconds.");
        }
    }

    private async Task ReadStandardOutputAsync(Process process)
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
    }

    private static async Task<string> ReadStandardErrorBoundedAsync(
        Process process)
    {
        var diagnostics = new StringBuilder();
        var buffer = new char[512];
        int count;
        while ((count = await process.StandardError.ReadAsync(
                   buffer,
                   CancellationToken.None)) != 0)
        {
            var remaining = MaximumDiagnosticLength - diagnostics.Length;
            if (remaining > 0)
                diagnostics.Append(buffer, 0, Math.Min(remaining, count));
        }
        return diagnostics.ToString();
    }

    private static Channel<string?> CreateChannel() =>
        Channel.CreateUnbounded<string?>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
        });
}
