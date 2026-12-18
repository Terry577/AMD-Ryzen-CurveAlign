// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;

namespace CurveAlign.WorkloadHelper;

internal static class BoostProbeProgram
{
    private const string Profile = "boost_probe_v1";
    private const int Revision = 1;
    private const int ParentLeaseMilliseconds = 3_000;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    internal static async Task<int> RunAsync(
        string[] args,
        CancellationTokenSource cancellation)
    {
        try
        {
            if (!Avx2.IsSupported || !Fma.IsSupported)
                return WriteError("AVX2_FMA3_UNSUPPORTED", "boost_probe_v1 requires AVX2 and FMA3.");
            var target = ParseTarget(ReadOption(args, "--target"));
            if (!int.TryParse(ReadOption(args, "--parent-pid"), out var parentId) ||
                parentId <= 0 || parentId == Environment.ProcessId)
            {
                return WriteError(
                    "INVALID_ARGUMENT",
                    "--parent-pid must identify the controlling process.");
            }
            return await RunCoreAsync(target, parentId, cancellation);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            return WriteError("BOOST_PROBE_FAILURE", exception.Message);
        }
    }

    private static async Task<int> RunCoreAsync(
        ProcessorTarget target,
        int parentId,
        CancellationTokenSource cancellation)
    {
        using var parent = Process.GetProcessById(parentId);
        if (parent.HasExited)
            throw new InvalidOperationException("The controlling process is not running.");
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
        var failures = new ConcurrentQueue<Exception>();
        var iterations = new long[1];
        using var initialized = new ManualResetEventSlim(false);
        var worker = new Thread(() => Work(
            target,
            iterations,
            failures,
            initialized,
            cancellation.Token))
        {
            IsBackground = true,
            Name = "CurveAlign-BoostProbe",
            Priority = ThreadPriority.AboveNormal,
        };
        worker.Start();
        if (!initialized.Wait(TimeSpan.FromSeconds(2)))
        {
            throw new InvalidOperationException(
                "boost_probe_v1 worker initialization timed out.");
        }
        if (failures.TryPeek(out var initializationFailure))
            throw new InvalidOperationException(
                initializationFailure.GetBaseException().Message);
        var started = Stopwatch.StartNew();
        var lastParentPing = Stopwatch.GetTimestamp();
        WriteJson(new ReadyMessage(
            "ready",
            Profile,
            Revision,
            target.Group,
            target.Processor,
            ParentLeaseMilliseconds));
        var commandTask = Task.Run(Console.ReadLine);
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                if (parent.HasExited)
                    throw new InvalidOperationException("The controlling process exited.");
                if (!worker.IsAlive)
                {
                    throw new InvalidOperationException(
                        "The boost worker stopped.");
                }
                if (failures.TryPeek(out var failure))
                {
                    throw new InvalidOperationException(
                        failure.GetBaseException().Message);
                }
                if (Stopwatch.GetElapsedTime(lastParentPing) >
                    TimeSpan.FromMilliseconds(ParentLeaseMilliseconds))
                {
                    throw new TimeoutException("The controlling process heartbeat expired.");
                }
                WriteJson(new HeartbeatMessage(
                    "heartbeat",
                    Profile,
                    Revision,
                    started.ElapsedMilliseconds,
                    Interlocked.Read(ref iterations[0])));
                var completed = await Task.WhenAny(
                    commandTask,
                    Task.Delay(500, cancellation.Token));
                if (completed != commandTask)
                    continue;
                var command = await commandTask;
                if (command is null || command.Equals("stop", StringComparison.OrdinalIgnoreCase))
                    break;
                var parts = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 ||
                    !parts[0].Equals("ping", StringComparison.OrdinalIgnoreCase) ||
                    !long.TryParse(parts[1], out var ping) || ping <= 0)
                {
                    throw new InvalidDataException("Invalid boost_probe_v1 command.");
                }
                lastParentPing = Stopwatch.GetTimestamp();
                commandTask = Task.Run(Console.ReadLine);
            }
            return 0;
        }
        finally
        {
            cancellation.Cancel();
            if (!worker.Join(TimeSpan.FromSeconds(2)))
                Environment.FailFast("boost_probe_v1 worker did not stop.");
            WriteJson(new StoppedMessage("stopped"));
        }
    }

    private static void Work(
        ProcessorTarget target,
        long[] iterations,
        ConcurrentQueue<Exception> failures,
        ManualResetEventSlim initialized,
        CancellationToken cancellationToken)
    {
        try
        {
            SetAffinity(target);
            var a = Vector256.Create(1.000001d);
            var b = Vector256.Create(1.0000001d);
            var c = Vector256.Create(0.0000001d);
            initialized.Set();
            while (!cancellationToken.IsCancellationRequested)
            {
                for (var index = 0; index < 4096; index++)
                {
                    a = Fma.MultiplyAdd(a, b, c);
                    b = Fma.MultiplyAdd(b, a, c);
                }
                if (!double.IsFinite(a.GetElement(0)) ||
                    !double.IsFinite(b.GetElement(0)))
                {
                    a = Vector256.Create(1.000001d);
                    b = Vector256.Create(1.0000001d);
                    c = Vector256.Create(0.0000001d);
                }
                Interlocked.Increment(ref iterations[0]);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            failures.Enqueue(exception);
            initialized.Set();
        }
    }

    private static ProcessorTarget ParseTarget(string? text)
    {
        var parts = text?.Split(':');
        if (parts is not { Length: 2 } ||
            !ushort.TryParse(parts[0], out var group) ||
            !byte.TryParse(parts[1], out var processor) || processor > 63)
        {
            throw new ArgumentException("--target must be one group:processor coordinate.");
        }
        return new ProcessorTarget(group, processor);
    }

    private static string? ReadOption(string[] args, string name)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[index + 1];
        }
        return null;
    }

    private static unsafe void SetAffinity(ProcessorTarget target)
    {
        var requested = new GroupAffinity
        {
            Mask = (nuint)1 << target.Processor,
            Group = target.Group,
        };
        if (!SetThreadGroupAffinity(GetCurrentThread(), &requested, null))
        {
            throw new InvalidOperationException(
                $"SetThreadGroupAffinity failed with error {Marshal.GetLastWin32Error()}.");
        }
    }

    private static int WriteError(string code, string message)
    {
        WriteJson(new ErrorMessage("error", code, message));
        return 2;
    }

    private static void WriteJson<T>(T message)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(message, JsonOptions));
        Console.Out.Flush();
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool SetThreadGroupAffinity(
        nint thread,
        GroupAffinity* requested,
        GroupAffinity* previous);

    [StructLayout(LayoutKind.Sequential)]
    private struct GroupAffinity
    {
        public nuint Mask;
        public ushort Group;
        public ushort Reserved0;
        public ushort Reserved1;
        public ushort Reserved2;
    }

    private readonly record struct ProcessorTarget(ushort Group, byte Processor);
    private sealed record ReadyMessage(
        string Kind,
        string Profile,
        int Revision,
        ushort Group,
        byte Processor,
        int ParentLeaseMilliseconds);
    private sealed record HeartbeatMessage(
        string Kind,
        string Profile,
        int Revision,
        long ElapsedMilliseconds,
        long Iterations);
    private sealed record StoppedMessage(string Kind);
    private sealed record ErrorMessage(string Kind, string Code, string Message);
}
