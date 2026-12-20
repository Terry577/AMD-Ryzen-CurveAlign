// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;

namespace CurveAlign.WorkloadHelper;

internal static class HeavyWorkloadProgram
{
    private const int PageBytes = 4096;
    private const int MaximumWorkers = 256;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
    };

    public static async Task<int> RunAsync(
        string[] args,
        CancellationTokenSource cancellation)
    {
        try
        {
            if (!Avx2.IsSupported || !Fma.IsSupported)
            {
                return WriteError(
                    "AVX2_FMA3_UNSUPPORTED",
                    "The heavy render workload requires AVX2 and FMA3.");
            }

            var targets = ParseTargets(ReadOption(args, "--targets"));
            var parentText = ReadOption(args, "--parent-pid");
            if (!int.TryParse(parentText, out var parentProcessId) ||
                parentProcessId <= 0 ||
                parentProcessId == Environment.ProcessId)
            {
                return WriteError(
                    "INVALID_ARGUMENT",
                    "--parent-pid must identify the controlling process.");
            }

            return await RunCoreAsync(
                targets,
                parentProcessId,
                cancellation);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            return WriteError("HEAVY_HELPER_FAILURE", exception.Message);
        }
    }

    private static async Task<int> RunCoreAsync(
        IReadOnlyList<ProcessorTarget> targets,
        int parentProcessId,
        CancellationTokenSource cancellation)
    {
        using var parent = OpenParent(parentProcessId);
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        var availablePhysicalBytes = GetAvailablePhysicalMemory();
        var allocatedBytes = HeavyWorkloadProfile.CalculateAllocatedBytes(
            availablePhysicalBytes,
            targets.Count);
        var kernel = new HeavyRenderKernel(allocatedBytes, targets.Count);
        using var startGate = new ManualResetEventSlim(false);
        using var initialized = new CountdownEvent(targets.Count);
        var activationGates = Enumerable.Range(0, targets.Count)
            .Select(_ => new ManualResetEventSlim(false))
            .ToArray();
        var failures = new ConcurrentQueue<Exception>();
        var iterations = new long[targets.Count];
        var checksums = new long[targets.Count];
        var workers = new List<Thread>(targets.Count);
        var cleanWorkerExit = false;
        var stoppedNormally = false;

        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                var workerIndex = index;
                var thread = new Thread(() => Work(
                    kernel,
                    targets[workerIndex],
                    workerIndex,
                    iterations,
                    checksums,
                    initialized,
                    startGate,
                    activationGates[workerIndex],
                    failures,
                    cancellation.Token))
                {
                    IsBackground = true,
                    Name = $"CurveAlign-HeavyRender-{workerIndex}",
                    Priority = ThreadPriority.BelowNormal,
                };
                workers.Add(thread);
                thread.Start();
            }

            if (!initialized.Wait(TimeSpan.FromSeconds(30)))
            {
                throw new TimeoutException(
                    "Timed out while preparing the heavy render workload.");
            }
            if (failures.TryPeek(out var initializationFailure))
            {
                throw new InvalidOperationException(
                    "A heavy-workload thread failed during initialization: " +
                    initializationFailure.GetBaseException().Message);
            }

            var activationOrder = CreateActivationOrder(targets.Count);
            var activeWorkers = ActivateWorkers(
                activationGates,
                activationOrder,
                currentCount: 0,
                HeavyWorkloadProfile.ActiveWorkersForStage(targets.Count, 1));
            startGate.Set();
            var runTimer = Stopwatch.StartNew();
            long lastHeartbeatSlot = 0;
            var lastParentPing = Stopwatch.GetTimestamp();
            var currentStage = 1;
            WriteJson(new HeavyReadyMessage(
                "ready",
                HeavyWorkloadProfile.Name,
                HeavyWorkloadProfile.Revision,
                targets.Count,
                activeWorkers,
                availablePhysicalBytes,
                allocatedBytes,
                HeavyWorkloadProfile.SharedBytes,
                "AVX2+FMA3",
                256,
                "below_normal",
                HeavyWorkloadProfile.WarmupMilliseconds,
                HeavyWorkloadProfile.ParentLeaseMilliseconds,
                "warming_up"));

            var commandTask = Task.Run(Console.ReadLine);
            while (!cancellation.IsCancellationRequested)
            {
                if (parent.HasExited)
                {
                    throw new InvalidOperationException(
                        "The controlling process exited.");
                }
                if (Stopwatch.GetElapsedTime(lastParentPing) >
                    TimeSpan.FromMilliseconds(
                        HeavyWorkloadProfile.ParentLeaseMilliseconds))
                {
                    throw new TimeoutException(
                        "The controlling process heartbeat expired.");
                }
                if (failures.TryPeek(out var failure))
                {
                    throw new InvalidOperationException(
                        "A heavy-workload thread failed: " +
                        failure.GetBaseException().Message);
                }
                var aliveWorkers = workers.Count(worker => worker.IsAlive);
                if (aliveWorkers != workers.Count)
                {
                    throw new InvalidOperationException(
                        $"Only {aliveWorkers}/{workers.Count} heavy-workload " +
                        "threads remain alive.");
                }

                var elapsedMilliseconds = runTimer.ElapsedMilliseconds;
                var stage = HeavyWorkloadProfile.StageForElapsedMilliseconds(
                    elapsedMilliseconds);
                if (elapsedMilliseconds < HeavyWorkloadProfile.WarmupMilliseconds &&
                    stage > currentStage)
                {
                    activeWorkers = ActivateWorkers(
                        activationGates,
                        activationOrder,
                        activeWorkers,
                        HeavyWorkloadProfile.ActiveWorkersForStage(
                            targets.Count,
                            stage));
                    currentStage = stage;
                }
                else if (
                    elapsedMilliseconds >= HeavyWorkloadProfile.WarmupMilliseconds &&
                    activeWorkers != targets.Count)
                {
                    activeWorkers = ActivateWorkers(
                        activationGates,
                        activationOrder,
                        activeWorkers,
                        targets.Count);
                }

                // Anchor to the run clock so polling delays do not accumulate.
                // A late poll reports only the current slot, never missed heartbeats.
                var heartbeatSlot = elapsedMilliseconds / HeavyWorkloadProfile.HeartbeatMilliseconds;
                if (heartbeatSlot > lastHeartbeatSlot)
                {
                    var warmingUp = elapsedMilliseconds <
                        HeavyWorkloadProfile.WarmupMilliseconds;
                    WriteJson(new HeavyHeartbeatMessage(
                        "heartbeat",
                        HeavyWorkloadProfile.Name,
                        HeavyWorkloadProfile.Revision,
                        warmingUp ? "warming_up" : "steady",
                        activeWorkers,
                        SumIterations(iterations),
                        elapsedMilliseconds,
                        Math.Min(
                            elapsedMilliseconds,
                            HeavyWorkloadProfile.WarmupMilliseconds),
                        Math.Max(
                            0,
                            elapsedMilliseconds -
                            HeavyWorkloadProfile.WarmupMilliseconds)));
                    lastHeartbeatSlot = heartbeatSlot;
                }

                var completed = await Task.WhenAny(
                    commandTask,
                    Task.Delay(50, cancellation.Token));
                if (completed != commandTask)
                    continue;

                var command = await commandTask;
                if (command is null ||
                    command.Trim().Equals(
                        "stop",
                        StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                var parts = command.Trim().Split(
                    ' ',
                    2,
                    StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 ||
                    !parts[0].Equals("ping", StringComparison.OrdinalIgnoreCase) ||
                    !long.TryParse(parts[1], out var pingId) ||
                    pingId <= 0)
                {
                    throw new InvalidDataException(
                        "The heavy-workload helper received an invalid command.");
                }
                lastParentPing = Stopwatch.GetTimestamp();
                commandTask = Task.Run(Console.ReadLine);
            }

            stoppedNormally = true;
            return 0;
        }
        finally
        {
            cancellation.Cancel();
            startGate.Set();
            foreach (var gate in activationGates)
                gate.Set();
            cleanWorkerExit = true;
            var stopStarted = Stopwatch.GetTimestamp();
            foreach (var worker in workers)
            {
                var remaining = TimeSpan.FromSeconds(2) -
                    Stopwatch.GetElapsedTime(stopStarted);
                if (remaining <= TimeSpan.Zero || !worker.Join(remaining))
                    cleanWorkerExit = false;
            }
            foreach (var gate in activationGates)
                gate.Dispose();
            if (cleanWorkerExit)
            {
                kernel.Dispose();
                if (stoppedNormally)
                    WriteJson(new HeavyStoppedMessage("stopped"));
            }
            else
            {
                Environment.FailFast(
                    "A heavy-workload worker did not stop before its memory " +
                    "could be safely released.");
            }
        }
    }

    private static void Work(
        HeavyRenderKernel kernel,
        ProcessorTarget target,
        int workerIndex,
        long[] iterations,
        long[] checksums,
        CountdownEvent initialized,
        ManualResetEventSlim startGate,
        ManualResetEventSlim activationGate,
        ConcurrentQueue<Exception> failures,
        CancellationToken cancellationToken)
    {
        var initializationReported = false;
        try
        {
            SetAffinity(target);
            kernel.InitializeWorkerScratch(workerIndex, cancellationToken);
            initialized.Signal();
            initializationReported = true;
            startGate.Wait(cancellationToken);
            activationGate.Wait(cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                var tileIndex = Interlocked.Read(ref iterations[workerIndex]);
                var checksum = kernel.ExecuteTile(workerIndex, tileIndex);
                Volatile.Write(ref checksums[workerIndex], checksum);
                Interlocked.Increment(ref iterations[workerIndex]);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            if (!initializationReported)
                initialized.Signal();
        }
        catch (Exception exception)
        {
            failures.Enqueue(exception);
            if (!initializationReported)
                initialized.Signal();
        }
    }

    private static int[] CreateActivationOrder(int workerCount) =>
        Enumerable.Range(0, workerCount)
            .OrderBy(index => index % 4)
            .ThenBy(index => index / 4)
            .ToArray();

    private static int ActivateWorkers(
        ManualResetEventSlim[] gates,
        int[] activationOrder,
        int currentCount,
        int targetCount)
    {
        if (targetCount < currentCount || targetCount > gates.Length)
            throw new ArgumentOutOfRangeException(nameof(targetCount));
        for (var index = currentCount; index < targetCount; index++)
            gates[activationOrder[index]].Set();
        return targetCount;
    }

    private static long SumIterations(long[] iterations)
    {
        long total = 0;
        for (var index = 0; index < iterations.Length; index++)
        {
            total = unchecked(
                total + Interlocked.Read(ref iterations[index]));
        }
        if (total < 0)
            throw new OverflowException("The heavy-workload iteration counter overflowed.");
        return total;
    }

    private static Process OpenParent(int parentProcessId)
    {
        try
        {
            var parent = Process.GetProcessById(parentProcessId);
            if (parent.HasExited)
            {
                parent.Dispose();
                throw new InvalidOperationException(
                    "The controlling process is not running.");
            }
            return parent;
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                "The controlling process is not running.",
                exception);
        }
    }

    private static List<ProcessorTarget> ParseTargets(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("--targets is required.");

        var targets = new List<ProcessorTarget>();
        var unique = new HashSet<(ushort Group, byte Number)>();
        foreach (var item in value.Split(
                     ',',
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(':');
            if (parts.Length != 2 ||
                !ushort.TryParse(parts[0], out var group) ||
                !byte.TryParse(parts[1], out var number) ||
                number >= 64)
            {
                throw new ArgumentException(
                    $"Invalid processor target '{item}'.");
            }
            if (!unique.Add((group, number)))
            {
                throw new ArgumentException(
                    $"Duplicate processor target '{item}'.");
            }
            targets.Add(new ProcessorTarget(group, number));
        }
        if (targets.Count is < 1 or > MaximumWorkers)
        {
            throw new ArgumentException(
                $"The heavy workload requires 1..{MaximumWorkers} targets.");
        }
        return targets;
    }

    private static string? ReadOption(
        string[] args,
        string option)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(option, StringComparison.OrdinalIgnoreCase))
                return args[index + 1];
        }
        return null;
    }

    private static ulong GetAvailablePhysicalMemory()
    {
        var status = new MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<MemoryStatusEx>(),
        };
        if (!GlobalMemoryStatusEx(ref status) || status.AvailablePhysical == 0)
        {
            throw new InvalidOperationException(
                $"GlobalMemoryStatusEx failed with error " +
                $"{Marshal.GetLastWin32Error()}.");
        }
        return status.AvailablePhysical;
    }

    private static unsafe void SetAffinity(ProcessorTarget target)
    {
        var requested = new GroupAffinity
        {
            Mask = (nuint)1 << target.Number,
            Group = target.Group,
        };
        if (!SetThreadGroupAffinity(GetCurrentThread(), &requested, null))
        {
            throw new InvalidOperationException(
                $"SetThreadGroupAffinity failed with error " +
                $"{Marshal.GetLastWin32Error()}.");
        }
    }

    private static int WriteError(string code, string message)
    {
        WriteJson(new HeavyErrorMessage("error", code, message));
        return 2;
    }

    private static void WriteJson<T>(T value)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
        Console.Out.Flush();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern unsafe bool SetThreadGroupAffinity(
        nint thread,
        GroupAffinity* requestedAffinity,
        GroupAffinity* previousAffinity);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GroupAffinity
    {
        public nuint Mask;
        public ushort Group;
        public ushort Reserved0;
        public ushort Reserved1;
        public ushort Reserved2;
    }

    private readonly record struct ProcessorTarget(
        ushort Group,
        byte Number);
}
