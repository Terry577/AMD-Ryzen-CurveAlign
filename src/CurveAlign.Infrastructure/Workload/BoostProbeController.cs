// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;

namespace CurveAlign.Infrastructure.Workload;

public sealed class BoostProbeController : IAsyncDisposable
{
    public const string Profile = "boost_probe_v1";
    public const int Revision = 1;
    private static readonly TimeSpan ReadyTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BackgroundDrainTimeout = TimeSpan.FromSeconds(5);
    private readonly string _executable;
    private readonly ProcessorCoordinate _target;
    private readonly string? _dotnetRoot;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _stdinGate = new(1, 1);
    private readonly object _disposeGate = new();
    private Process? _process;
    private WindowsJobObject? _job;
    private Task? _monitorTask;
    private Task? _pingTask;
    private long _lastHeartbeat;
    private int _started;
    private Task? _disposeTask;

    public BoostProbeController(
        string executable,
        ProcessorCoordinate target,
        string? dotnetRoot = null)
    {
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable))
            throw new FileNotFoundException("Workload Helper not found.", _executable);
        if (target.Processor > 63)
            throw new ArgumentOutOfRangeException(nameof(target));
        _target = target;
        _dotnetRoot = dotnetRoot;
    }

    public bool IsHealthy =>
        _process is { HasExited: false } &&
        _monitorTask is { IsCompleted: false } &&
        Volatile.Read(ref _lastHeartbeat) != 0 &&
        Stopwatch.GetElapsedTime(Volatile.Read(ref _lastHeartbeat)) <= HeartbeatTimeout;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
            throw new InvalidOperationException("boost_probe_v1 is already started.");
        var info = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "run-boost-probe",
                "--target",
                $"{_target.Group.ToString(CultureInfo.InvariantCulture)}:" +
                _target.Processor.ToString(CultureInfo.InvariantCulture),
                "--parent-pid",
                Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            ],
            _dotnetRoot);
        info.RedirectStandardInput = true;
        var process = new Process { StartInfo = info };
        _process = process;
        try
        {
            if (!process.Start())
                throw new BackendException("Could not start boost_probe_v1.");
            _job = WindowsJobObject.CreateAndAssign(process);
            using var timeout = new CancellationTokenSource(ReadyTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);
            var first = await process.StandardOutput.ReadLineAsync(linked.Token);
            ParseReady(first);
            Volatile.Write(ref _lastHeartbeat, Stopwatch.GetTimestamp());
            _monitorTask = MonitorAsync(process, _lifetime.Token);
            _pingTask = PingAsync(process, _lifetime.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await StopAfterFailureAsync();
            throw new BackendException("boost_probe_v1 did not become ready in time.");
        }
        catch
        {
            await StopAfterFailureAsync();
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is null)
            return;
        _lifetime.Cancel();
        var callerCanceled = false;
        Exception? cleanupError = null;
        try
        {
            if (!process.HasExited)
            {
                await _stdinGate.WaitAsync(cancellationToken);
                try
                {
                    await process.StandardInput.WriteLineAsync(
                        "stop".AsMemory(),
                        cancellationToken);
                    await process.StandardInput.FlushAsync(cancellationToken);
                }
                finally
                {
                    _stdinGate.Release();
                }
            }
            await process.WaitForExitAsync(cancellationToken).WaitAsync(
                StopTimeout,
                cancellationToken);
        }
        catch (Exception exception) when (
            exception is TimeoutException or IOException or InvalidOperationException or
            Win32Exception or
            OperationCanceledException)
        {
            ProcessRunner.TryKill(process);
            callerCanceled = exception is OperationCanceledException &&
                             cancellationToken.IsCancellationRequested;
        }
        finally
        {
            // Close the kill-on-close Job before awaiting either redirected
            // stdout or the ping loop. Those tasks must not be able to hold
            // window shutdown hostage when a helper stops responding.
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
        }
        try
        {
            if (!process.HasExited)
            {
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(
                    StopTimeout,
                    CancellationToken.None);
            }
        }
        catch (Exception exception) when (
            exception is TimeoutException or InvalidOperationException or Win32Exception)
        {
            cleanupError ??= new BackendException(
                "boost_probe_v1 could not be terminated.",
                exception);
        }
        try
        {
            await ObserveBackgroundTasksBoundedAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        if (callerCanceled)
            throw new OperationCanceledException(cancellationToken);
        if (cleanupError is not null)
            throw cleanupError;
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
            return new ValueTask(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await StopAsync(CancellationToken.None);
        }
        finally
        {
            _job?.Dispose();
            _job = null;
            var process = _process;
            _process = null;
            process?.Dispose();
            _stdinGate.Dispose();
            _lifetime.Dispose();
        }
    }

    private async Task MonitorAsync(Process process, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested &&
               await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
        {
            ParseHeartbeatOrStopped(line);
        }
        if (!cancellationToken.IsCancellationRequested)
            throw new BackendException("boost_probe_v1 stopped unexpectedly.");
    }

    private async Task PingAsync(Process process, CancellationToken cancellationToken)
    {
        long sequence = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            if (!IsHealthy)
                throw new BackendException("boost_probe_v1 heartbeat expired.");
            sequence++;
            await _stdinGate.WaitAsync(cancellationToken);
            try
            {
                await process.StandardInput.WriteLineAsync(
                    $"ping {sequence.ToString(CultureInfo.InvariantCulture)}".AsMemory(),
                    cancellationToken);
                await process.StandardInput.FlushAsync(cancellationToken);
            }
            finally
            {
                _stdinGate.Release();
            }
        }
    }

    private void ParseReady(string? line)
    {
        using var document = Parse(line);
        var root = document.RootElement;
        RequireProperties(root,
        [
            "kind", "profile", "revision", "group", "processor",
            "parentLeaseMilliseconds",
        ]);
        if (root.GetProperty("kind").GetString() != "ready" ||
            root.GetProperty("profile").GetString() != Profile ||
            root.GetProperty("revision").GetInt32() != Revision ||
            root.GetProperty("group").GetUInt16() != _target.Group ||
            root.GetProperty("processor").GetByte() != _target.Processor ||
            root.GetProperty("parentLeaseMilliseconds").GetInt32() != 3_000)
        {
            throw new BackendException("boost_probe_v1 returned an invalid ready message.");
        }
    }

    private void ParseHeartbeatOrStopped(string line)
    {
        using var document = Parse(line);
        var root = document.RootElement;
        var kind = root.GetProperty("kind").GetString();
        if (kind == "stopped")
        {
            RequireProperties(root, ["kind"]);
            return;
        }
        RequireProperties(root, ["kind", "profile", "revision", "elapsedMilliseconds", "iterations"]);
        if (kind != "heartbeat" ||
            root.GetProperty("profile").GetString() != Profile ||
            root.GetProperty("revision").GetInt32() != Revision ||
            root.GetProperty("elapsedMilliseconds").GetInt64() < 0 ||
            root.GetProperty("iterations").GetInt64() < 0)
        {
            throw new BackendException("boost_probe_v1 returned an invalid heartbeat.");
        }
        Volatile.Write(ref _lastHeartbeat, Stopwatch.GetTimestamp());
    }

    private static JsonDocument Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || line.Length > 4_096)
            throw new BackendException("boost_probe_v1 returned invalid output.");
        try
        {
            return JsonDocument.Parse(line, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 3,
            });
        }
        catch (JsonException exception)
        {
            throw new BackendException("boost_probe_v1 returned invalid JSON.", exception);
        }
    }

    private static void RequireProperties(JsonElement root, IReadOnlyList<string> names)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new BackendException("boost_probe_v1 returned an invalid message.");
        var index = 0;
        foreach (var property in root.EnumerateObject())
        {
            if (index >= names.Count || property.Name != names[index])
                throw new BackendException("boost_probe_v1 returned an invalid message.");
            index++;
        }
        if (index != names.Count)
            throw new BackendException("boost_probe_v1 returned an incomplete message.");
    }

    private async Task StopAfterFailureAsync()
    {
        var process = _process;
        if (process is null)
            return;
        _lifetime.Cancel();
        ProcessRunner.TryKill(process);
        try
        {
            _job?.Dispose();
        }
        catch
        {
            // The startup exception remains the actionable failure.
        }
        _job = null;
        try
        {
            await process.WaitForExitAsync().WaitAsync(StopTimeout);
        }
        catch (TimeoutException)
        {
        }
        try
        {
            await ObserveBackgroundTasksBoundedAsync();
        }
        catch
        {
            // The startup exception remains the actionable failure.
        }
        process.Dispose();
        _process = null;
    }

    private async Task ObserveBackgroundTasksBoundedAsync()
    {
        var drain = ObserveBackgroundTasksAsync();
        try
        {
            await drain.WaitAsync(BackgroundDrainTimeout);
        }
        catch (TimeoutException exception)
        {
            _ = drain.ContinueWith(
                completed => _ = completed.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted |
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw new BackendException(
                "boost_probe_v1 background streams did not terminate.",
                exception);
        }
    }

    private async Task ObserveBackgroundTasksAsync()
    {
        foreach (var task in new[] { _monitorTask, _pingTask })
        {
            if (task is null)
                continue;
            try
            {
                await task;
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
            {
            }
        }
        _monitorTask = null;
        _pingTask = null;
    }
}
