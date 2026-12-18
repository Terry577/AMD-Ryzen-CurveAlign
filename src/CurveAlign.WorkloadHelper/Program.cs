// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;

namespace CurveAlign.WorkloadHelper;

internal static class Program
{
    private const int VectorBytes = 32;
    private const int PageBytes = 4096;
    private const int VectorsPerBurst = 2;
    private const int PauseInstructionsPerBurst = 262144;
    private const int PagesPerInitializationYield = 64;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public static async Task<int> Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            if (args.Length > 0 &&
                args[0].Equals("run-heavy", StringComparison.OrdinalIgnoreCase))
            {
                return await HeavyWorkloadProgram.RunAsync(
                    args,
                    cancellation);
            }
            if (args.Length > 0 &&
                args[0].Equals("run-boost-probe", StringComparison.OrdinalIgnoreCase))
            {
                return await BoostProbeProgram.RunAsync(args, cancellation);
            }
            if (args.Length == 0 || !args[0].Equals("run", StringComparison.OrdinalIgnoreCase))
            {
                return WriteError(
                    "INVALID_ARGUMENT",
                    "Usage: run --memory-percent <1..25> --targets <group:number,...>");
            }

            if (!Avx2.IsSupported)
            {
                return WriteError("AVX2_UNSUPPORTED", "The processor or operating system lacks AVX2.");
            }

            var percentageText = ReadOption(args, "--memory-percent") ?? "5";
            if (!double.TryParse(
                    percentageText,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var memoryPercent)
                || !double.IsFinite(memoryPercent)
                || memoryPercent < 1.0
                || memoryPercent > 25.0)
            {
                return WriteError(
                    "INVALID_ARGUMENT",
                    "--memory-percent must be between 1 and 25.");
            }

            var targetText = ReadOption(args, "--targets");
            var targets = ParseTargets(targetText);
            return await Run(memoryPercent, targets, cancellation);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            return WriteError("HELPER_FAILURE", exception.Message);
        }
    }

    private static async Task<int> Run(
        double memoryPercent,
        IReadOnlyList<ProcessorTarget> targets,
        CancellationTokenSource cancellation)
    {
        Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
        var totalPhysicalBytes = GetTotalPhysicalMemory();
        var requestedBytes = checked((ulong)(totalPhysicalBytes * memoryPercent / 100.0));
        var minimumBytes = checked((ulong)targets.Count * PageBytes);
        var allocatedBytes = Math.Max(requestedBytes, minimumBytes);
        allocatedBytes -= allocatedBytes % VectorBytes;
        var memory = Allocate(allocatedBytes);

        using var startGate = new ManualResetEventSlim(false);
        using var loadGate = new ManualResetEventSlim(true);
        using var initialized = new CountdownEvent(targets.Count);
        var failures = new ConcurrentQueue<Exception>();
        var iterations = new long[targets.Count];
        var activeBursts = new int[targets.Count];
        var loadGeneration = new long[] { 1 };
        var observedLoadGeneration = new long[targets.Count];
        var workers = new List<Thread>(targets.Count);
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                var workerIndex = index;
                var range = Slice(allocatedBytes, targets.Count, workerIndex);
                var thread = new Thread(
                    () => Work(
                        memory,
                        range.Start,
                        range.Length,
                        targets[workerIndex],
                        workerIndex,
                        iterations,
                        initialized,
                        startGate,
                        loadGate,
                        activeBursts,
                        loadGeneration,
                        observedLoadGeneration,
                        failures,
                        cancellation.Token))
                {
                    IsBackground = true,
                    Name = $"CurveAlign-AVX2-{workerIndex}",
                    Priority = ThreadPriority.BelowNormal
                };
                workers.Add(thread);
                thread.Start();
            }

            if (!initialized.Wait(TimeSpan.FromMinutes(2)))
            {
                throw new TimeoutException("Timed out while preparing the memory workload.");
            }
            if (failures.TryPeek(out var initializationFailure))
            {
                throw new InvalidOperationException(
                    "A workload thread failed during initialization: "
                    + initializationFailure.GetBaseException().Message);
            }

            startGate.Set();
            await WaitForGenerationAsync(
                observedLoadGeneration,
                expectedGeneration: 1,
                cancellation.Token);
            WriteJson(
                new ReadyMessage(
                    "ready",
                    targets.Count,
                    allocatedBytes,
                    memoryPercent,
                    "AVX2",
                    "continuous_ultralight",
                    VectorsPerBurst,
                    PauseInstructionsPerBurst,
                    true,
                    "below_normal",
                    true));

            var loadActive = true;
            var command = Task.Run(Console.ReadLine);
            while (!cancellation.IsCancellationRequested)
            {
                if (failures.TryPeek(out var failure))
                {
                    throw new InvalidOperationException(
                        "A workload thread failed: " + failure.GetBaseException().Message);
                }

                var activeWorkers = workers.Count(thread => thread.IsAlive);
                if (activeWorkers != workers.Count)
                {
                    throw new InvalidOperationException(
                        $"Only {activeWorkers}/{workers.Count} workload threads remain active.");
                }

                WriteJson(
                    new HeartbeatMessage(
                        "heartbeat",
                        activeWorkers,
                        iterations.Sum(),
                        loadActive));
                var completed = await Task.WhenAny(command, Task.Delay(1000, cancellation.Token));
                if (completed != command)
                {
                    continue;
                }

                var line = await command;
                if (line is null || line.Trim().Equals("stop", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }
                var commandParts = line.Trim().Split(
                    ' ',
                    2,
                    StringSplitOptions.RemoveEmptyEntries);
                var commandName = commandParts[0];
                if (commandName.Equals("pause", StringComparison.OrdinalIgnoreCase))
                {
                    if (commandParts.Length != 2 ||
                        !long.TryParse(commandParts[1], out var requestId) ||
                        requestId <= 0)
                    {
                        WriteJson(new ErrorMessage(
                            "error",
                            "INVALID_COMMAND",
                            "pause requires a positive request id."));
                        command = Task.Run(Console.ReadLine);
                        continue;
                    }
                    loadGate.Reset();
                    while (AnyActiveBurst(activeBursts))
                    {
                        await Task.Delay(1, cancellation.Token);
                    }
                    loadActive = false;
                    WriteJson(new StateMessage("state", false, requestId));
                }
                else if (commandName.Equals("resume", StringComparison.OrdinalIgnoreCase))
                {
                    if (commandParts.Length != 2 ||
                        !long.TryParse(commandParts[1], out var requestId) ||
                        requestId <= 0)
                    {
                        WriteJson(new ErrorMessage(
                            "error",
                            "INVALID_COMMAND",
                            "resume requires a positive request id."));
                        command = Task.Run(Console.ReadLine);
                        continue;
                    }
                    var generation = Interlocked.Increment(ref loadGeneration[0]);
                    loadGate.Set();
                    await WaitForGenerationAsync(
                        observedLoadGeneration,
                        generation,
                        cancellation.Token);
                    loadActive = true;
                    WriteJson(new StateMessage("state", true, requestId));
                }
                command = Task.Run(Console.ReadLine);
            }

            return 0;
        }
        finally
        {
            cancellation.Cancel();
            startGate.Set();
            loadGate.Set();
            foreach (var worker in workers)
            {
                worker.Join(TimeSpan.FromSeconds(5));
            }
            Free(memory);
            WriteJson(new StoppedMessage("stopped"));
        }
    }

    private static unsafe void Work(
        nint memoryHandle,
        ulong start,
        ulong length,
        ProcessorTarget target,
        int workerIndex,
        long[] iterations,
        CountdownEvent initialized,
        ManualResetEventSlim startGate,
        ManualResetEventSlim loadGate,
        int[] activeBursts,
        long[] loadGeneration,
        long[] observedLoadGeneration,
        ConcurrentQueue<Exception> failures,
        CancellationToken cancellation)
    {
        var initializationReported = false;
        try
        {
            var memory = (byte*)memoryHandle;
            SetAffinity(target);
            var touchedPages = 0;
            for (ulong offset = 0; offset < length; offset += PageBytes)
            {
                memory[(nint)(start + offset)] = (byte)workerIndex;
                touchedPages++;
                if (touchedPages % PagesPerInitializationYield == 0
                    && cancellation.WaitHandle.WaitOne(1))
                {
                    cancellation.ThrowIfCancellationRequested();
                }
            }
            initialized.Signal();
            initializationReported = true;
            startGate.Wait(cancellation);

            var pattern = Vector256.Create((byte)(0x5A ^ workerIndex));
            var cursor = start;
            var end = start + length;
            while (!cancellation.IsCancellationRequested)
            {
                loadGate.Wait(cancellation);
                cancellation.ThrowIfCancellationRequested();
                var generation = Volatile.Read(ref loadGeneration[0]);
                Volatile.Write(
                    ref observedLoadGeneration[workerIndex],
                    generation);
                Volatile.Write(ref activeBursts[workerIndex], 1);
                try
                {
                    if (!loadGate.IsSet)
                        continue;
                    for (var vector = 0; vector < VectorsPerBurst; vector++)
                    {
                        if (cursor + VectorBytes > end)
                        {
                            cursor = start;
                        }
                        var pointer = memory + (nint)cursor;
                        var value = Avx.LoadVector256(pointer);
                        Avx.Store(pointer, Avx2.Xor(value, pattern));
                        cursor += VectorBytes;
                    }
                    Interlocked.Increment(ref iterations[workerIndex]);
                    PauseMany(PauseInstructionsPerBurst);
                    Thread.Yield();
                }
                finally
                {
                    Volatile.Write(ref activeBursts[workerIndex], 0);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!initializationReported)
            {
                initialized.Signal();
            }
        }
        catch (Exception exception)
        {
            failures.Enqueue(exception);
            if (!initializationReported)
            {
                initialized.Signal();
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PauseMany(int count)
    {
        for (var iteration = 0; iteration < count; iteration++)
        {
            X86Base.Pause();
        }
    }

    private static bool AnyActiveBurst(int[] activeBursts)
    {
        for (var index = 0; index < activeBursts.Length; index++)
        {
            if (Volatile.Read(ref activeBursts[index]) != 0)
                return true;
        }
        return false;
    }

    private static async Task WaitForGenerationAsync(
        long[] observedLoadGeneration,
        long expectedGeneration,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            var allObserved = true;
            for (var index = 0; index < observedLoadGeneration.Length; index++)
            {
                if (Volatile.Read(ref observedLoadGeneration[index]) <
                    expectedGeneration)
                {
                    allObserved = false;
                    break;
                }
            }
            if (allObserved)
                return;
            await Task.Delay(1, cancellationToken);
        }
    }

    private static MemoryRange Slice(ulong totalBytes, int count, int index)
    {
        var vectors = totalBytes / VectorBytes;
        var startVector = vectors * (ulong)index / (ulong)count;
        var endVector = vectors * (ulong)(index + 1) / (ulong)count;
        return new MemoryRange(
            startVector * VectorBytes,
            (endVector - startVector) * VectorBytes);
    }

    private static List<ProcessorTarget> ParseTargets(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("--targets is required.");
        }

        var targets = new List<ProcessorTarget>();
        var unique = new HashSet<(ushort Group, byte Number)>();
        foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(':');
            if (parts.Length != 2
                || !ushort.TryParse(parts[0], out var group)
                || !byte.TryParse(parts[1], out var number)
                || number >= 64)
            {
                throw new ArgumentException($"Invalid processor target '{item}'.");
            }
            if (!unique.Add((group, number)))
            {
                throw new ArgumentException($"Duplicate processor target '{item}'.");
            }
            targets.Add(new ProcessorTarget(group, number));
        }

        if (targets.Count == 0)
        {
            throw new ArgumentException("At least one processor target is required.");
        }
        return targets;
    }

    private static ulong GetTotalPhysicalMemory()
    {
        var status = new MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
        };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical == 0)
        {
            throw new InvalidOperationException(
                $"GlobalMemoryStatusEx failed with error {Marshal.GetLastWin32Error()}.");
        }
        return status.TotalPhysical;
    }

    private static unsafe nint Allocate(ulong allocatedBytes)
    {
        var memory = (byte*)NativeMemory.AlignedAlloc((nuint)allocatedBytes, VectorBytes);
        if (memory is null)
        {
            throw new InvalidOperationException(
                $"Could not allocate {allocatedBytes} bytes for the memory workload.");
        }
        return (nint)memory;
    }

    private static unsafe void Free(nint memory)
    {
        NativeMemory.AlignedFree((void*)memory);
    }

    private static unsafe void SetAffinity(ProcessorTarget target)
    {
        var requested = new GroupAffinity
        {
            Mask = (nuint)1 << target.Number,
            Group = target.Group
        };
        if (!SetThreadGroupAffinity(GetCurrentThread(), &requested, null))
        {
            throw new InvalidOperationException(
                $"SetThreadGroupAffinity failed with error {Marshal.GetLastWin32Error()}.");
        }
    }

    private static string? ReadOption(string[] args, string option)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals(option, StringComparison.OrdinalIgnoreCase))
            {
                return args[index + 1];
            }
        }
        return null;
    }

    private static int WriteError(string code, string message)
    {
        WriteJson(new ErrorMessage("error", code, message));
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
    private unsafe struct GroupAffinity
    {
        public nuint Mask;
        public ushort Group;
        public fixed ushort Reserved[3];
    }

    private readonly record struct ProcessorTarget(ushort Group, byte Number);
    private readonly record struct MemoryRange(ulong Start, ulong Length);
}
