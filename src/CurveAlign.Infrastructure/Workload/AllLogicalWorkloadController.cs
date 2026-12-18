// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Workload;

public sealed class AllLogicalWorkloadController : IWorkloadController
{
    private static readonly JsonSerializerOptions ProtocolJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
    private readonly string _executable;
    private readonly LogicalProcessorLocation[] _targets;
    private readonly TimeSpan _startupTimeout;
    private readonly TimeSpan _heartbeatTimeout;
    private readonly TimeSpan _stateTransitionTimeout = TimeSpan.FromSeconds(5);
    private readonly string? _dotnetRoot;
    private readonly Channel<WorkloadMessage> _messages = Channel.CreateUnbounded<WorkloadMessage>();
    private Process? _process;
    private Task? _readerTask;
    private string? _failure;
    private int _activeWorkers;
    private bool _loadActive;
    private long _lastHeartbeatTimestamp;
    private long _commandId;
    private bool _disposed;

    public AllLogicalWorkloadController(
        string executable,
        IReadOnlyList<LogicalProcessorLocation> targets,
        TimeSpan? startupTimeout = null,
        TimeSpan? heartbeatTimeout = null,
        string? dotnetRoot = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The workload helper requires Windows.");
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable))
            throw new FileNotFoundException("Workload Helper not found.", _executable);
        if (targets.Count == 0 || targets.Select(item => item.GlobalId).Distinct().Count() != targets.Count)
            throw new ArgumentException("Logical processor targets must be non-empty and unique.");
        _targets = targets.OrderBy(item => item.GlobalId).ToArray();
        _startupTimeout = startupTimeout ?? TimeSpan.FromSeconds(120);
        _heartbeatTimeout = heartbeatTimeout ?? TimeSpan.FromSeconds(5);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            _startupTimeout,
            TimeSpan.Zero,
            nameof(startupTimeout));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            _heartbeatTimeout,
            TimeSpan.Zero,
            nameof(heartbeatTimeout));
        _dotnetRoot = dotnetRoot;
    }

    public int WorkerCount => _targets.Length;
    public int ActiveWorkerCount
    {
        get
        {
            DrainMessages();
            return _activeWorkers;
        }
    }
    public long AllocatedBytes { get; private set; }
    public string InstructionSet { get; private set; } = "";
    public string LoadProfile { get; private set; } = "";

    public bool IsRunning
    {
        get
        {
            if (_process is null || _process.HasExited)
                return false;
            DrainMessages();
            if (_failure is not null || !_loadActive ||
                _activeWorkers != WorkerCount || _lastHeartbeatTimestamp == 0)
                return false;
            return Stopwatch.GetElapsedTime(_lastHeartbeatTimestamp) <= _heartbeatTimeout;
        }
    }

    public async Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_process is not null)
        {
            if (_process.HasExited)
            {
                await DisposeProcessAsync(_process);
                _process = null;
            }
            else
            {
                DrainMessages();
                if (_failure is not null || _activeWorkers != WorkerCount ||
                    _lastHeartbeatTimestamp == 0 ||
                    Stopwatch.GetElapsedTime(_lastHeartbeatTimestamp) > _heartbeatTimeout)
                {
                    throw new BackendException(
                        _failure ?? "Workload Helper stopped responding.");
                }
                if (_loadActive)
                    return;
                await SendCommandAndAwaitStateAsync(
                    _process,
                    "resume",
                    expectedActive: true,
                    cancellationToken);
                if (!IsRunning)
                    throw new BackendException("Workload Helper did not resume.");
                return;
            }
        }
        var targetSpecification = string.Join(
            ",",
            _targets.Select(target => $"{target.Group}:{target.ProcessorNumber}"));
        var info = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "run",
                "--memory-percent",
                ProductLimits.InternalMemoryAllocationPercent.ToString(
                    "G",
                    CultureInfo.InvariantCulture),
                "--targets",
                targetSpecification,
            ],
            _dotnetRoot);
        info.RedirectStandardInput = true;
        _failure = null;
        _loadActive = false;
        _activeWorkers = 0;
        _lastHeartbeatTimestamp = 0;
        _process = new Process { StartInfo = info };
        try
        {
            if (!_process.Start())
                throw new BackendException("Could not start Workload Helper.");
            var process = _process;
            _readerTask = Task.Run(async () =>
            {
                while (await process.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                    await _messages.Writer.WriteAsync(ParseMessage(line));
            }, CancellationToken.None);
            using var timeout = new CancellationTokenSource(_startupTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);
            while (true)
            {
                if (process.HasExited)
                    throw new BackendException(
                        _failure ?? $"Workload Helper exited with code {process.ExitCode}.");
                var message = await _messages.Reader.ReadAsync(linked.Token);
                HandleMessage(message);
                if (_failure is not null)
                    throw new BackendException(_failure);
                if (message.Kind == "ready")
                {
                    if (_activeWorkers != WorkerCount || !_loadActive)
                    {
                        throw new BackendException(
                            "Workload Helper started in an incomplete state.");
                    }
                    return;
                }
            }
        }
        catch
        {
            var process = _process;
            _process = null;
            if (process is not null)
            {
                ProcessRunner.TryKill(process);
                await DisposeProcessAsync(process);
            }
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        if (process is null)
            return;
        if (process.HasExited)
        {
            await DisposeProcessAsync(process);
            _process = null;
            return;
        }
        DrainMessages();
        if (_failure is not null)
        {
            ProcessRunner.TryKill(process);
            await DisposeProcessAsync(process);
            _process = null;
            return;
        }
        if (!_loadActive)
            return;
        try
        {
            await SendCommandAndAwaitStateAsync(
                process,
                "pause",
                expectedActive: false,
                cancellationToken);
        }
        catch (Exception exception) when (
            exception is IOException or OperationCanceledException or
            InvalidOperationException or BackendException)
        {
            ProcessRunner.TryKill(process);
            await DisposeProcessAsync(process);
            _process = null;
            if (exception is OperationCanceledException && cancellationToken.IsCancellationRequested)
                throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        var process = _process;
        _process = null;
        if (process is null)
            return;
        if (!process.HasExited)
        {
            try
            {
                await process.StandardInput.WriteLineAsync("stop");
                await process.StandardInput.FlushAsync(CancellationToken.None);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (Exception exception) when (
                exception is IOException or OperationCanceledException or
                InvalidOperationException)
            {
                ProcessRunner.TryKill(process);
            }
        }
        await DisposeProcessAsync(process);
    }

    private async Task SendCommandAndAwaitStateAsync(
        Process process,
        string command,
        bool expectedActive,
        CancellationToken cancellationToken)
    {
        var requestId = Interlocked.Increment(ref _commandId);
        await process.StandardInput.WriteLineAsync($"{command} {requestId}");
        await process.StandardInput.FlushAsync(cancellationToken);
        using var timeout = new CancellationTokenSource(_stateTransitionTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);
        while (true)
        {
            if (process.HasExited)
                throw new BackendException(
                    _failure ?? $"Workload Helper exited with code {process.ExitCode}.");
            WorkloadMessage message;
            try
            {
                message = await _messages.Reader.ReadAsync(linked.Token);
            }
            catch (OperationCanceledException) when (
                timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new BackendException(
                    $"Workload Helper did not acknowledge '{command}'.");
            }
            HandleMessage(message);
            if (_failure is not null)
                throw new BackendException(_failure);
            if (message.Kind == "state" &&
                message.RequestId == requestId &&
                _loadActive == expectedActive)
                return;
        }
    }

    private async Task DisposeProcessAsync(Process process)
    {
        if (_readerTask is not null)
        {
            await _readerTask;
            _readerTask = null;
        }
        process.Dispose();
        _activeWorkers = 0;
        _loadActive = false;
        _lastHeartbeatTimestamp = 0;
    }

    private void DrainMessages()
    {
        while (_messages.Reader.TryRead(out var message))
            HandleMessage(message);
    }

    private void HandleMessage(WorkloadMessage message)
    {
        switch (message.Kind)
        {
            case "ready":
                _activeWorkers = message.WorkerCount;
                _loadActive = message.LoadActive;
                AllocatedBytes = message.AllocatedBytes;
                InstructionSet = message.InstructionSet;
                LoadProfile = message.LoadProfile;
                if (InstructionSet != "AVX2")
                    _failure = "Workload Helper did not confirm AVX2.";
                else if (LoadProfile != "continuous_ultralight")
                    _failure = "Workload Helper did not confirm the continuous ultralight profile.";
                _lastHeartbeatTimestamp = Stopwatch.GetTimestamp();
                break;
            case "heartbeat":
                _activeWorkers = message.ActiveWorkers;
                _loadActive = message.LoadActive;
                _lastHeartbeatTimestamp = Stopwatch.GetTimestamp();
                break;
            case "state":
                _loadActive = message.LoadActive;
                _lastHeartbeatTimestamp = Stopwatch.GetTimestamp();
                break;
            case "error":
                _failure = message.Message ?? "Workload Helper failed.";
                break;
        }
    }

    private static WorkloadMessage ParseMessage(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<WorkloadMessage>(line, ProtocolJsonOptions)
                   ?? new WorkloadMessage { Kind = "error", Message = "Empty helper message." };
        }
        catch (JsonException)
        {
            return new WorkloadMessage { Kind = "error", Message = "Workload Helper emitted invalid JSON." };
        }
    }

    private sealed record WorkloadMessage
    {
        public string Kind { get; init; } = "";
        public int WorkerCount { get; init; }
        public int ActiveWorkers { get; init; }
        public long AllocatedBytes { get; init; }
        public string InstructionSet { get; init; } = "";
        public string LoadProfile { get; init; } = "";
        public bool LoadActive { get; init; }
        public long RequestId { get; init; }
        public string? Message { get; init; }
    }
}
