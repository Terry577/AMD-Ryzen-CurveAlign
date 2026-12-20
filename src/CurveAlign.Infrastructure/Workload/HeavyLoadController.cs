// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Processes;
using CurveAlign.Infrastructure.Topology;

namespace CurveAlign.Infrastructure.Workload;

public sealed class HeavyLoadController : IHeavyWorkloadController
{
    internal const string ExpectedProfile = "render_stability_v1";
    internal const int ExpectedRevision = 1;
    internal const int ExpectedWarmupMilliseconds = 10_000;
    internal const int ExpectedParentLeaseMilliseconds = 3_000;
    internal const ulong ExpectedSharedBytes = 64UL * 1024 * 1024;
    internal const ulong MinimumAllocatedBytes = 128UL * 1024 * 1024;
    public const ulong MinimumAvailableBytes = MinimumAllocatedBytes * 20;
    internal const ulong MaximumAllocatedBytes = 512UL * 1024 * 1024;
    private const ulong BytesPerWorker = 2UL * 1024 * 1024;
    private const int MaximumProtocolLineBytes = 16 * 1024;
    private static readonly TimeSpan DefaultStartupTimeout =
        TimeSpan.FromSeconds(30);
    private static readonly TimeSpan DefaultHeartbeatTimeout =
        TimeSpan.FromSeconds(2);
    private static readonly TimeSpan KeepaliveInterval =
        TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StopTimeout =
        TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BackgroundDrainTimeout =
        TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions ProtocolJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };
    private static readonly Dictionary<string, HashSet<string>>
        ProtocolFields = new(
            StringComparer.Ordinal)
        {
            ["ready"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "kind",
                "profile",
                "revision",
                "worker_count",
                "active_workers",
                "available_physical_bytes",
                "allocated_bytes",
                "shared_bytes",
                "instruction_set",
                "maximum_vector_bits",
                "scheduler_priority",
                "warmup_milliseconds",
                "parent_lease_milliseconds",
                "phase",
            },
            ["heartbeat"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "kind",
                "profile",
                "revision",
                "phase",
                "active_workers",
                "iterations",
                "elapsed_milliseconds",
                "warmup_elapsed_milliseconds",
                "steady_elapsed_milliseconds",
            },
            ["stopped"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "kind",
            },
            ["error"] = new HashSet<string>(StringComparer.Ordinal)
            {
                "kind",
                "code",
                "message",
            },
        };

    private readonly string _executable;
    private readonly LogicalProcessorLocation[] _targets;
    private readonly TimeSpan _startupTimeout;
    private readonly TimeSpan _heartbeatTimeout;
    private readonly string? _dotnetRoot;
    private readonly Channel<HeavyProtocolMessage> _messages =
        Channel.CreateUnbounded<HeavyProtocolMessage>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
            });
    private readonly SemaphoreSlim _stdinGate = new(1, 1);
    private readonly object _disposeGate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CancellationTokenSource _keepalive = new();
    private readonly TaskCompletionSource _ready = new(
        TaskCreationOptions.RunContinuationsAsynchronously);
    private Process? _process;
    private WindowsJobObject? _job;
    private Task? _readerTask;
    private Task? _stderrTask;
    private Task? _keepaliveTask;
    private Task? _monitorTask;
    private string _standardError = "";
    private string? _failure;
    private HeavyWorkloadPhase _phase = HeavyWorkloadPhase.Starting;
    private long _lastHeartbeatTimestamp;
    private long _lastElapsedMilliseconds = -1;
    private long _lastIterations = -1;
    private int _started;
    private int _stopping;
    private Task? _disposeTask;

    public HeavyLoadController(
        string executable,
        IReadOnlyList<LogicalProcessorLocation> targets,
        TimeSpan? startupTimeout = null,
        TimeSpan? heartbeatTimeout = null,
        string? dotnetRoot = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException(
                "The heavy-workload helper requires Windows.");
        }
        _executable = Path.GetFullPath(executable);
        if (!File.Exists(_executable))
            throw new FileNotFoundException("Workload Helper not found.", _executable);
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count is < 1 or > 256 ||
            targets.Select(target => target.GlobalId).Distinct().Count() !=
            targets.Count ||
            targets.Select(target => (target.Group, target.ProcessorNumber))
                .Distinct().Count() != targets.Count)
        {
            throw new ArgumentException(
                "Heavy-workload processor targets must be non-empty and unique.",
                nameof(targets));
        }
        _targets = targets.OrderBy(target => target.GlobalId).ToArray();
        _startupTimeout = startupTimeout ?? DefaultStartupTimeout;
        _heartbeatTimeout = heartbeatTimeout ?? DefaultHeartbeatTimeout;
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

    public event Action<HeavyWorkloadProgress>? ProgressUpdated;

    public Task Completion => _monitorTask ?? Task.CompletedTask;

    public bool IsRunning
    {
        get
        {
            var process = _process;
            if (process is null ||
                Volatile.Read(ref _started) == 0 ||
                Volatile.Read(ref _stopping) != 0 ||
                _failure is not null ||
                !_ready.Task.IsCompletedSuccessfully ||
                process.HasExited ||
                _phase is not (
                    HeavyWorkloadPhase.WarmingUp or HeavyWorkloadPhase.Steady) ||
                _lastHeartbeatTimestamp == 0)
            {
                return false;
            }
            return Stopwatch.GetElapsedTime(_lastHeartbeatTimestamp) <=
                _heartbeatTimeout;
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException(
                "The heavy-workload controller is already started.");
        }

        var targetSpecification = string.Join(
            ",",
            _targets.Select(target =>
                $"{target.Group}:{target.ProcessorNumber}"));
        var info = ProcessRunner.CreateStartInfo(
            _executable,
            [
                "run-heavy",
                "--targets",
                targetSpecification,
                "--parent-pid",
                Environment.ProcessId.ToString(
                    System.Globalization.CultureInfo.InvariantCulture),
            ],
            _dotnetRoot);
        ConfigureHeavyRuntime(info);
        info.RedirectStandardInput = true;
        var process = new Process { StartInfo = info };
        _process = process;
        try
        {
            if (!process.Start())
            {
                throw new BackendException(
                    "Could not start the heavy Workload Helper.");
            }
            _job = WindowsJobObject.CreateAndAssign(process);
            _readerTask = ReadStandardOutputAsync(process);
            _stderrTask = ReadStandardErrorAsync(process);
            _monitorTask = MonitorProtocolAsync(process);

            using var timeout = new CancellationTokenSource(_startupTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeout.Token);
            try
            {
                await _ready.Task.WaitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (
                timeout.IsCancellationRequested &&
                !cancellationToken.IsCancellationRequested)
            {
                throw new BackendException(
                    "The heavy Workload Helper did not become ready in time.");
            }
            _keepaliveTask = KeepParentLeaseAliveAsync(process);
            if (!IsRunning)
            {
                throw new BackendException(
                    _failure ??
                    "The heavy Workload Helper did not remain running.");
            }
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
        if (Interlocked.Exchange(ref _stopping, 1) == 0)
        {
            _keepalive.Cancel();
            if (!process.HasExited)
            {
                try
                {
                    await WriteCommandAsync(
                        process,
                        "stop",
                        cancellationToken);
                }
                catch (Exception exception) when (
                    exception is IOException or InvalidOperationException or
                    OperationCanceledException)
                {
                    ProcessRunner.TryKill(process);
                    if (exception is OperationCanceledException &&
                        cancellationToken.IsCancellationRequested)
                    {
                        // The forced kill below is the cleanup boundary. Honor
                        // caller cancellation only after the helper is gone.
                    }
                }
            }
        }

        try
        {
            await Completion.WaitAsync(
                StopTimeout,
                CancellationToken.None);
        }
        catch (TimeoutException)
        {
            ProcessRunner.TryKill(process);
        }
        catch when (Volatile.Read(ref _stopping) != 0)
        {
            ProcessRunner.TryKill(process);
        }

        if (!process.HasExited)
        {
            ProcessRunner.TryKill(process);
            using var exitTimeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(5));
            try
            {
                await process.WaitForExitAsync(exitTimeout.Token);
            }
            catch (OperationCanceledException)
            {
                throw new BackendException(
                    "The heavy Workload Helper could not be terminated.");
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeGate)
            return new ValueTask(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        Exception? cleanupError = null;
        try
        {
            await StopAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            cleanupError = exception;
        }
        _lifetime.Cancel();
        _keepalive.Cancel();
        var process = _process;
        // Reader tasks use redirected pipes and must never be awaited while a
        // hostile/stuck helper still owns those handles. Kill best-effort and
        // then close the kill-on-close Job before beginning any background drain.
        if (process is not null)
            ProcessRunner.TryKill(process);
        try
        {
            _job?.Dispose();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        _job = null;
        try
        {
            await AwaitBackgroundTasksBoundedAsync();
        }
        catch (Exception exception)
        {
            cleanupError ??= exception;
        }
        _process?.Dispose();
        _process = null;
        _stdinGate.Dispose();
        _lifetime.Dispose();
        _keepalive.Dispose();
        if (cleanupError is not null)
            throw cleanupError;
    }

    private async Task ReadStandardOutputAsync(Process process)
    {
        Exception? failure = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync(
                       _lifetime.Token) is { } line)
            {
                await _messages.Writer.WriteAsync(
                    ParseMessage(line),
                    _lifetime.Token);
            }
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            _messages.Writer.TryComplete(failure);
        }
    }

    private async Task ReadStandardErrorAsync(Process process)
    {
        try
        {
            _standardError = await process.StandardError.ReadToEndAsync(
                _lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
    }

    private async Task KeepParentLeaseAliveAsync(Process process)
    {
        long pingId = 0;
        try
        {
            while (!_keepalive.IsCancellationRequested && !process.HasExited)
            {
                await WriteCommandAsync(
                    process,
                    $"ping {Interlocked.Increment(ref pingId)}",
                    _keepalive.Token);
                await Task.Delay(KeepaliveInterval, _keepalive.Token);
            }
        }
        catch (OperationCanceledException) when (_keepalive.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (
            exception is IOException or InvalidOperationException)
        {
            if (Volatile.Read(ref _stopping) == 0)
            {
                _messages.Writer.TryWrite(new HeavyProtocolMessage
                {
                    Kind = "error",
                    Code = "PARENT_LEASE_FAILURE",
                    Message = exception.Message,
                });
            }
        }
    }

    private async Task MonitorProtocolAsync(Process process)
    {
        try
        {
            while (true)
            {
                var readTask = _messages.Reader.ReadAsync(
                    _lifetime.Token).AsTask();
                if (_ready.Task.IsCompletedSuccessfully)
                {
                    var completed = await Task.WhenAny(
                        readTask,
                        Task.Delay(_heartbeatTimeout, _lifetime.Token));
                    if (completed != readTask)
                    {
                        throw new BackendException(
                            "The heavy Workload Helper heartbeat became stale.");
                    }
                }
                var message = await readTask;
                if (HandleMessage(message))
                {
                    if (!process.HasExited)
                    {
                        using var exitTimeout = new CancellationTokenSource(
                            StopTimeout);
                        await process.WaitForExitAsync(exitTimeout.Token);
                    }
                    if (process.ExitCode != 0 &&
                        Volatile.Read(ref _stopping) == 0)
                    {
                        throw new BackendException(
                            BuildExitMessage(process.ExitCode));
                    }
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception) when (Volatile.Read(ref _stopping) != 0)
        {
        }
        catch (Exception exception)
        {
            _failure = exception.Message;
            _ready.TrySetException(exception);
            ProcessRunner.TryKill(process);
            throw;
        }
    }

    private bool HandleMessage(HeavyProtocolMessage message)
    {
        switch (message.Kind)
        {
            case "ready":
                ValidateReady(message);
                _phase = HeavyWorkloadPhase.WarmingUp;
                _lastElapsedMilliseconds = 0;
                _lastIterations = -1;
                _lastHeartbeatTimestamp = Stopwatch.GetTimestamp();
                ReportProgress(
                    _phase,
                    message.ActiveWorkers,
                    iterations: 0,
                    elapsedMilliseconds: 0,
                    warmupElapsedMilliseconds: 0,
                    steadyElapsedMilliseconds: 0);
                _ready.TrySetResult();
                return false;
            case "heartbeat":
                ValidateHeartbeat(message);
                _phase = message.Phase == "warming_up"
                    ? HeavyWorkloadPhase.WarmingUp
                    : HeavyWorkloadPhase.Steady;
                _lastElapsedMilliseconds = message.ElapsedMilliseconds;
                _lastIterations = message.Iterations;
                _lastHeartbeatTimestamp = Stopwatch.GetTimestamp();
                ReportProgress(
                    _phase,
                    message.ActiveWorkers,
                    message.Iterations,
                    message.ElapsedMilliseconds,
                    message.WarmupElapsedMilliseconds,
                    message.SteadyElapsedMilliseconds);
                return false;
            case "stopped":
                if (Volatile.Read(ref _stopping) == 0)
                {
                    throw new BackendException(
                        "The heavy Workload Helper stopped unexpectedly.");
                }
                _phase = HeavyWorkloadPhase.Stopped;
                var elapsed = Math.Max(0, _lastElapsedMilliseconds);
                ReportProgress(
                    _phase,
                    activeWorkers: 0,
                    iterations: Math.Max(0, _lastIterations),
                    elapsedMilliseconds: elapsed,
                    warmupElapsedMilliseconds: Math.Min(
                        elapsed,
                        ExpectedWarmupMilliseconds),
                    steadyElapsedMilliseconds: Math.Max(
                        0,
                        elapsed - ExpectedWarmupMilliseconds));
                return true;
            case "error":
                throw new BackendException(
                    $"Heavy Workload Helper {message.Code}: {message.Message}");
            default:
                throw new InvalidDataException(
                    "The heavy Workload Helper emitted an unknown message.");
        }
    }

    private void ValidateReady(HeavyProtocolMessage message)
    {
        if (_ready.Task.IsCompleted)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper emitted duplicate readiness.");
        }
        ValidateReadyMessage(message, _targets.Length);
    }

    internal static void ValidateReadyMessage(
        HeavyProtocolMessage message,
        int expectedWorkerCount)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedWorkerCount, 1);
        ulong expectedAllocatedBytes;
        try
        {
            expectedAllocatedBytes = CalculateExpectedAllocatedBytes(
                message.AvailablePhysicalBytes,
                expectedWorkerCount);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper reported an invalid memory budget.",
                exception);
        }
        if (message.Profile != ExpectedProfile ||
            message.Revision != ExpectedRevision ||
            message.WorkerCount != expectedWorkerCount ||
            message.ActiveWorkers != ExpectedActiveWorkers(expectedWorkerCount, 1) ||
            message.AvailablePhysicalBytes == 0 ||
            message.AllocatedBytes != expectedAllocatedBytes ||
            message.SharedBytes != ExpectedSharedBytes ||
            message.InstructionSet != "AVX2+FMA3" ||
            message.MaximumVectorBits != 256 ||
            message.SchedulerPriority != "below_normal" ||
            message.WarmupMilliseconds != ExpectedWarmupMilliseconds ||
            message.ParentLeaseMilliseconds !=
                ExpectedParentLeaseMilliseconds ||
            message.Phase != "warming_up")
        {
            throw new InvalidDataException(
                "The heavy Workload Helper did not confirm the pinned profile.");
        }
    }

    private void ValidateHeartbeat(HeavyProtocolMessage message)
    {
        if (!_ready.Task.IsCompletedSuccessfully)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper emitted a heartbeat before readiness.");
        }
        ValidateHeartbeatMessage(
            message,
            _targets.Length,
            _lastElapsedMilliseconds,
            _lastIterations);
    }

    internal static void ValidateHeartbeatMessage(
        HeavyProtocolMessage message,
        int expectedWorkerCount,
        long previousElapsedMilliseconds,
        long previousIterations)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedWorkerCount, 1);
        if (message.Profile != ExpectedProfile ||
            message.Revision != ExpectedRevision ||
            message.ElapsedMilliseconds <= previousElapsedMilliseconds ||
            message.Iterations <= previousIterations ||
            message.WarmupElapsedMilliseconds != Math.Min(
                message.ElapsedMilliseconds,
                ExpectedWarmupMilliseconds) ||
            message.SteadyElapsedMilliseconds != Math.Max(
                0,
                message.ElapsedMilliseconds - ExpectedWarmupMilliseconds))
        {
            throw new InvalidDataException(
                "The heavy Workload Helper heartbeat was invalid or stale.");
        }

        if (message.ElapsedMilliseconds < ExpectedWarmupMilliseconds)
        {
            var stage = StageForElapsedMilliseconds(
                message.ElapsedMilliseconds);
            if (message.Phase != "warming_up" ||
                message.ActiveWorkers !=
                    ExpectedActiveWorkers(expectedWorkerCount, stage))
            {
                throw new InvalidDataException(
                    "The heavy Workload Helper warm-up stage was invalid.");
            }
        }
        else if (message.Phase != "steady" ||
                 message.ActiveWorkers != expectedWorkerCount)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper steady state was invalid.");
        }
    }

    private void ReportProgress(
        HeavyWorkloadPhase phase,
        int activeWorkers,
        long iterations,
        long elapsedMilliseconds,
        long warmupElapsedMilliseconds,
        long steadyElapsedMilliseconds)
    {
        ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
            phase,
            _targets.Length,
            activeWorkers,
            iterations,
            elapsedMilliseconds,
            warmupElapsedMilliseconds,
            steadyElapsedMilliseconds));
    }

    private async Task WriteCommandAsync(
        Process process,
        string command,
        CancellationToken cancellationToken)
    {
        await _stdinGate.WaitAsync(cancellationToken);
        try
        {
            if (process.HasExited)
                throw new InvalidOperationException("The helper process exited.");
            await process.StandardInput.WriteLineAsync(
                command.AsMemory(),
                cancellationToken);
            await process.StandardInput.FlushAsync(cancellationToken);
        }
        finally
        {
            _stdinGate.Release();
        }
    }

    private async Task StopAfterFailureAsync()
    {
        Interlocked.Exchange(ref _stopping, 1);
        _keepalive.Cancel();
        var process = _process;
        if (process is not null)
            ProcessRunner.TryKill(process);
        _lifetime.Cancel();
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
            await AwaitBackgroundTasksBoundedAsync();
        }
        catch
        {
            // The startup exception is the actionable failure.
        }
    }

    private async Task AwaitBackgroundTasksBoundedAsync()
    {
        var drain = AwaitBackgroundTasksAsync();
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
                "The heavy Workload Helper background streams did not terminate.",
                exception);
        }
    }

    private async Task AwaitBackgroundTasksAsync()
    {
        if (_keepaliveTask is not null)
            await _keepaliveTask;
        if (_readerTask is not null)
            await _readerTask;
        if (_stderrTask is not null)
            await _stderrTask;
        if (_monitorTask is not null)
        {
            try
            {
                await _monitorTask;
            }
            catch when (Volatile.Read(ref _stopping) != 0)
            {
            }
        }
    }

    private string BuildExitMessage(int exitCode)
    {
        var error = _standardError.Trim();
        return error.Length == 0
            ? $"The heavy Workload Helper exited with code {exitCode}."
            : $"The heavy Workload Helper exited with code {exitCode}: {error}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile;
        public ulong TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    public static ulong AvailablePhysicalBytes()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return status.AvailablePhysical;
    }

    internal static ulong CalculateExpectedAllocatedBytes(
        ulong availablePhysicalBytes,
        int workerCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        var fivePercent = availablePhysicalBytes / 20;
        fivePercent -= fivePercent % 32;
        if (fivePercent < MinimumAllocatedBytes)
        {
            throw new InvalidOperationException(
                "At least 2.5 GiB of available physical memory is required for the " +
                "heavy workload.");
        }
        var desired = checked(
            ExpectedSharedBytes + BytesPerWorker * (ulong)workerCount);
        desired = Math.Clamp(
            desired,
            MinimumAllocatedBytes,
            MaximumAllocatedBytes);
        var allocated = Math.Min(desired, fivePercent);
        return allocated - allocated % 32;
    }

    internal static int StageForElapsedMilliseconds(long elapsedMilliseconds) =>
        elapsedMilliseconds switch
        {
            < 2_500 => 1,
            < 5_000 => 2,
            < 7_500 => 3,
            _ => 4,
        };

    internal static int ExpectedActiveWorkers(int workerCount, int stage)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        if (stage is < 1 or > 4)
            throw new ArgumentOutOfRangeException(nameof(stage));
        return checked((workerCount * stage + 3) / 4);
    }

    internal static void ConfigureHeavyRuntime(ProcessStartInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        var inheritedOverrides = info.Environment.Keys.Where(key =>
                key.StartsWith(
                    "DOTNET_EnableAVX512",
                    StringComparison.OrdinalIgnoreCase) ||
                key.StartsWith(
                    "COMPlus_EnableAVX512",
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();
        foreach (var key in inheritedOverrides)
        {
            info.Environment[key] = "0";
        }
        foreach (var prefix in new[] { "DOTNET_", "COMPlus_" })
        {
            info.Environment[$"{prefix}EnableAVX512F"] = "0";
            info.Environment[$"{prefix}EnableAVX512F_VL"] = "0";
            info.Environment[$"{prefix}EnableAVX512BW"] = "0";
            info.Environment[$"{prefix}EnableAVX512BW_VL"] = "0";
            info.Environment[$"{prefix}EnableAVX512CD"] = "0";
            info.Environment[$"{prefix}EnableAVX512CD_VL"] = "0";
            info.Environment[$"{prefix}EnableAVX512DQ"] = "0";
            info.Environment[$"{prefix}EnableAVX512DQ_VL"] = "0";
            info.Environment[$"{prefix}EnableAVX512VBMI"] = "0";
            info.Environment[$"{prefix}EnableAVX512VBMI_VL"] = "0";
        }
    }

    internal static HeavyProtocolMessage ParseMessage(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            throw new InvalidDataException(
                "The heavy Workload Helper emitted an empty message.");
        }
        if (line.Length > MaximumProtocolLineBytes ||
            Encoding.UTF8.GetByteCount(line) > MaximumProtocolLineBytes)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper emitted an oversized message.");
        }
        try
        {
            using var document = JsonDocument.Parse(line, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 4,
            });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException(
                    "The heavy Workload Helper message was not an object.");
            }

            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!fields.Add(property.Name))
                {
                    throw new InvalidDataException(
                        "The heavy Workload Helper message contained a duplicate field.");
                }
            }
            if (!document.RootElement.TryGetProperty("kind", out var kindProperty) ||
                kindProperty.ValueKind != JsonValueKind.String ||
                kindProperty.GetString() is not { } kind ||
                !ProtocolFields.TryGetValue(kind, out var expectedFields) ||
                !fields.SetEquals(expectedFields))
            {
                throw new InvalidDataException(
                    "The heavy Workload Helper message fields were invalid.");
            }

            return JsonSerializer.Deserialize<HeavyProtocolMessage>(
                       line,
                       ProtocolJsonOptions) ??
                   throw new InvalidDataException(
                       "The heavy Workload Helper emitted an empty message.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "The heavy Workload Helper emitted invalid JSON.",
                exception);
        }
    }

    internal sealed record HeavyProtocolMessage
    {
        public string Kind { get; init; } = "";
        public string Profile { get; init; } = "";
        public int Revision { get; init; }
        public int WorkerCount { get; init; }
        public int ActiveWorkers { get; init; }
        public ulong AvailablePhysicalBytes { get; init; }
        public ulong AllocatedBytes { get; init; }
        public ulong SharedBytes { get; init; }
        public string InstructionSet { get; init; } = "";
        public int MaximumVectorBits { get; init; }
        public string SchedulerPriority { get; init; } = "";
        public int WarmupMilliseconds { get; init; }
        public int ParentLeaseMilliseconds { get; init; }
        public string Phase { get; init; } = "";
        public long Iterations { get; init; }
        public long ElapsedMilliseconds { get; init; }
        public long WarmupElapsedMilliseconds { get; init; }
        public long SteadyElapsedMilliseconds { get; init; }
        public string Code { get; init; } = "";
        public string Message { get; init; } = "";
    }
}
