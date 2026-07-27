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
    private readonly IReadOnlyList<LogicalProcessorLocation> _targets;
    private readonly TimeSpan _startupTimeout;
    private readonly TimeSpan _heartbeatTimeout;
    private readonly string? _dotnetRoot;
    private readonly Channel<WorkloadMessage> _messages = Channel.CreateUnbounded<WorkloadMessage>();
    private Process? _process;
    private Task? _readerTask;
    private string? _failure;
    private int _activeWorkers;
    private long _lastHeartbeatTimestamp;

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

    public int WorkerCount => _targets.Count;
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
            if (_failure is not null || _activeWorkers != WorkerCount || _lastHeartbeatTimestamp == 0)
                return false;
            return Stopwatch.GetElapsedTime(_lastHeartbeatTimestamp) <= _heartbeatTimeout;
        }
    }

    public async Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
    {
        if (_process is not null)
        {
            if (!IsRunning)
                throw new BackendException(_failure ?? "Workload Helper stopped responding.");
            return;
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
                    if (_activeWorkers != WorkerCount)
                        throw new BackendException("Workload Helper started an incomplete worker set.");
                    return;
                }
            }
        }
        catch
        {
            await StopAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        _process = null;
        if (process is null)
            return;
        if (!process.HasExited)
        {
            try
            {
                await process.StandardInput.WriteLineAsync("stop");
                await process.StandardInput.FlushAsync(cancellationToken);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (Exception exception) when (
                exception is IOException or OperationCanceledException or InvalidOperationException)
            {
                ProcessRunner.TryKill(process);
            }
        }
        if (_readerTask is not null)
        {
            await _readerTask;
            _readerTask = null;
        }
        process.Dispose();
        _activeWorkers = 0;
        _lastHeartbeatTimestamp = 0;
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);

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
        public string? Message { get; init; }
    }
}
