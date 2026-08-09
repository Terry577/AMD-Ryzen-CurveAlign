using System.Diagnostics;
using System.Runtime.Intrinsics.X86;
using System.Text;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Application;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Workload;
using CurveAlign.WorkloadHelper;

namespace CurveAlign.Tests;

public sealed class HeavyLoadInfrastructureTests
{
    [Fact]
    public void MonitorDefaultsMatchThePinnedTelemetryContract()
    {
        var options = new HeavyLoadMonitorOptions();

        Assert.Equal(TimeSpan.FromSeconds(5), options.InitialTelemetryTimeout);
        Assert.Equal(TimeSpan.FromSeconds(1.5), options.TelemetryTimeout);
    }

    [Fact]
    public void TelemetryTemperatureValidationUsesCliBoundaries()
    {
        HeavyLoadMonitorSession.ValidateTelemetrySample(
            Sample(1, 500, -50),
            previous: null);
        HeavyLoadMonitorSession.ValidateTelemetrySample(
            Sample(2, 1_000, 150),
            Sample(1, 500, -50));

        Assert.Throws<SensorException>(() =>
            HeavyLoadMonitorSession.ValidateTelemetrySample(
                Sample(1, 500, -50.01),
                previous: null));
        Assert.Throws<SensorException>(() =>
            HeavyLoadMonitorSession.ValidateTelemetrySample(
                Sample(1, 500, 150.01),
                previous: null));
    }

    [Fact]
    public void AvailableMemoryAllocationIsBoundedAndSharedByBothSides()
    {
        const ulong gibibyte = 1024UL * 1024 * 1024;
        var minimumAvailable = 5UL * gibibyte / 2;

        Assert.Throws<InvalidOperationException>(() =>
            HeavyWorkloadProfile.CalculateAllocatedBytes(
                minimumAvailable - 1,
                8));
        Assert.Equal(
            HeavyWorkloadProfile.MinimumBytes,
            HeavyWorkloadProfile.CalculateAllocatedBytes(
                minimumAvailable,
                8));

        var cappedByAvailable =
            HeavyWorkloadProfile.CalculateAllocatedBytes(4 * gibibyte, 128);
        Assert.Equal(214_748_352UL, cappedByAvailable);
        Assert.Equal(
            cappedByAvailable,
            HeavyLoadController.CalculateExpectedAllocatedBytes(
                4 * gibibyte,
                128));

        Assert.Equal(
            HeavyWorkloadProfile.MaximumBytes,
            HeavyWorkloadProfile.CalculateAllocatedBytes(
                64 * gibibyte,
                256));
    }

    [Fact]
    public void WarmupStagesDistributeAllWorkersAcrossFourSteps()
    {
        Assert.Equal(1, HeavyWorkloadProfile.StageForElapsedMilliseconds(0));
        Assert.Equal(2, HeavyWorkloadProfile.StageForElapsedMilliseconds(2_500));
        Assert.Equal(3, HeavyWorkloadProfile.StageForElapsedMilliseconds(5_000));
        Assert.Equal(4, HeavyWorkloadProfile.StageForElapsedMilliseconds(7_500));
        Assert.Equal(4, HeavyWorkloadProfile.StageForElapsedMilliseconds(10_000));
        Assert.Equal(3, HeavyWorkloadProfile.ActiveWorkersForStage(10, 1));
        Assert.Equal(5, HeavyWorkloadProfile.ActiveWorkersForStage(10, 2));
        Assert.Equal(8, HeavyWorkloadProfile.ActiveWorkersForStage(10, 3));
        Assert.Equal(10, HeavyWorkloadProfile.ActiveWorkersForStage(10, 4));
    }

    [Fact]
    public void HeavyRuntimeDisablesAvx512AndKernelContainsNoWideIntrinsics()
    {
        var startInfo = new ProcessStartInfo();
        startInfo.Environment["DOTNET_EnableAVX512F"] = "1";
        startInfo.Environment["COMPlus_EnableAVX512F"] = "1";
        startInfo.Environment["COMPlus_EnableAVX512F_custom"] = "1";

        HeavyLoadController.ConfigureHeavyRuntime(startInfo);

        var disabled = startInfo.Environment
            .Where(pair =>
                pair.Key.StartsWith(
                    "DOTNET_EnableAVX512",
                    StringComparison.OrdinalIgnoreCase) ||
                pair.Key.StartsWith(
                    "COMPlus_EnableAVX512",
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.True(disabled.Length >= 20);
        Assert.All(disabled, pair => Assert.Equal("0", pair.Value));

        var helperMetadata = Encoding.UTF8.GetString(
            File.ReadAllBytes(typeof(HeavyRenderKernel).Assembly.Location));
        Assert.DoesNotContain("Vector512", helperMetadata, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "Avx512",
            helperMetadata,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ClosingJobObjectTerminatesAnIdleChildProcess()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var windowsDirectory = Environment.GetFolderPath(
            Environment.SpecialFolder.Windows);
        var powershell = Path.Combine(
            windowsDirectory,
            "System32",
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        Assert.True(File.Exists(powershell), "Windows PowerShell was not found.");
        using var child = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = powershell,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            },
        };
        child.StartInfo.ArgumentList.Add("-NoLogo");
        child.StartInfo.ArgumentList.Add("-NoProfile");
        child.StartInfo.ArgumentList.Add("-NonInteractive");
        child.StartInfo.ArgumentList.Add("-Command");
        child.StartInfo.ArgumentList.Add("Start-Sleep -Seconds 300");
        WindowsJobObject? job = null;
        try
        {
            Assert.True(child.Start());
            job = WindowsJobObject.CreateAndAssign(child);
            Assert.False(child.HasExited);

            job.Dispose();
            job = null;
            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(10));
            await child.WaitForExitAsync(timeout.Token);

            Assert.True(child.HasExited);
        }
        finally
        {
            job?.Dispose();
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                using var cleanupTimeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(10));
                await child.WaitForExitAsync(cleanupTimeout.Token);
            }
        }
    }

    [Fact]
    public void ReadyContractRequiresExactPinnedProfileAndAvailableMemoryProof()
    {
        var ready = CreateReadyMessage(workerCount: 16);

        HeavyLoadController.ValidateReadyMessage(ready, expectedWorkerCount: 16);

        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateReadyMessage(
                ready with { Profile = "continuous_ultralight" },
                16));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateReadyMessage(
                ready with { Revision = 2 },
                16));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateReadyMessage(
                ready with { AllocatedBytes = ready.AllocatedBytes + 32 },
                16));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateReadyMessage(
                ready with { WorkerCount = 15 },
                16));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateReadyMessage(
                ready with { MaximumVectorBits = 512 },
                16));
    }

    [Fact]
    public void HeartbeatContractRejectsStaleOrIncorrectWarmupProgress()
    {
        var heartbeat = new HeavyLoadController.HeavyProtocolMessage
        {
            Kind = "heartbeat",
            Profile = HeavyLoadController.ExpectedProfile,
            Revision = HeavyLoadController.ExpectedRevision,
            Phase = "warming_up",
            ActiveWorkers = 8,
            Iterations = 500,
            ElapsedMilliseconds = 5_100,
            WarmupElapsedMilliseconds = 5_100,
            SteadyElapsedMilliseconds = 0,
        };

        HeavyLoadController.ValidateHeartbeatMessage(
            heartbeat,
            expectedWorkerCount: 10,
            previousElapsedMilliseconds: 4_500,
            previousIterations: 400);

        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateHeartbeatMessage(
                heartbeat with { Iterations = 400 },
                10,
                4_500,
                400));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateHeartbeatMessage(
                heartbeat with { ActiveWorkers = 7 },
                10,
                4_500,
                400));
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ValidateHeartbeatMessage(
                heartbeat with { Phase = "steady" },
                10,
                4_500,
                400));
    }

    [Fact]
    public void HeartbeatContractAcceptsFullWorkerSteadyState()
    {
        var heartbeat = new HeavyLoadController.HeavyProtocolMessage
        {
            Kind = "heartbeat",
            Profile = HeavyLoadController.ExpectedProfile,
            Revision = HeavyLoadController.ExpectedRevision,
            Phase = "steady",
            ActiveWorkers = 16,
            Iterations = 5_000,
            ElapsedMilliseconds = 12_500,
            WarmupElapsedMilliseconds = 10_000,
            SteadyElapsedMilliseconds = 2_500,
        };

        HeavyLoadController.ValidateHeartbeatMessage(
            heartbeat,
            expectedWorkerCount: 16,
            previousElapsedMilliseconds: 12_000,
            previousIterations: 4_500);
    }

    [Fact]
    public void ProtocolParserReadsSnakeCaseMessages()
    {
        const string json = """
            {"kind":"heartbeat","profile":"render_stability_v1","revision":1,
             "phase":"steady","active_workers":16,"iterations":42,
             "elapsed_milliseconds":10500,"warmup_elapsed_milliseconds":10000,
             "steady_elapsed_milliseconds":500}
            """;

        var parsed = HeavyLoadController.ParseMessage(json);

        Assert.Equal("heartbeat", parsed.Kind);
        Assert.Equal(16, parsed.ActiveWorkers);
        Assert.Equal(42, parsed.Iterations);
        Assert.Equal(500, parsed.SteadyElapsedMilliseconds);
    }

    [Theory]
    [InlineData("{\"kind\":\"stopped\",\"unknown\":true}")]
    [InlineData("{\"kind\":\"stopped\",\"kind\":\"stopped\"}")]
    [InlineData("{\"kind\":\"stopped\"} trailing")]
    [InlineData("[]")]
    public void ProtocolParserRejectsNonCanonicalMessages(string line)
    {
        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ParseMessage(line));
    }

    [Fact]
    public void ProtocolParserRejectsOversizedMessages()
    {
        var line = "{\"kind\":\"error\",\"code\":\"E\",\"message\":\"" +
                   new string('x', 16 * 1024) +
                   "\"}";

        Assert.Throws<InvalidDataException>(() =>
            HeavyLoadController.ParseMessage(line));
    }

    [Fact]
    public void RenderKernelIsDeterministicForTheSameTile()
    {
        if (!Avx2.IsSupported || !Fma.IsSupported)
            return;
        using var kernel = new HeavyRenderKernel(
            HeavyWorkloadProfile.MinimumBytes,
            workerCount: 2);
        kernel.InitializeWorkerScratch(0, CancellationToken.None);

        var first = kernel.ExecuteTile(workerIndex: 0, tileIndex: 17);
        var second = kernel.ExecuteTile(workerIndex: 0, tileIndex: 17);

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task SessionReadsTelemetryBeforeStartingTheWorkload()
    {
        var calls = new List<string>();
        var telemetry = new FakeTelemetryProvider(calls, Sample(1, 500, 62));
        var workload = new FakeHeavyController(calls);
        await using var session = new HeavyLoadMonitorSession(
            workload,
            telemetry,
            FastMonitorOptions());
        HeavyWorkloadTelemetrySample? observed = null;
        var phases = new List<HeavyWorkloadPhase>();
        session.TelemetryUpdated += sample => observed = sample;
        session.PhaseChanged += phase => phases.Add(phase);

        await session.StartAsync(CancellationToken.None);

        Assert.Equal(
            ["telemetry_start", "telemetry_read", "workload_start"],
            calls.Take(3));
        Assert.NotNull(observed);
        Assert.Contains(HeavyWorkloadPhase.WarmingUp, phases);
        Assert.Equal(HeavyWorkloadPhase.WarmingUp, session.CurrentPhase);
        Assert.True(session.IsRunning);
        workload.ReportPhase(HeavyWorkloadPhase.Steady);
        Assert.Equal(HeavyWorkloadPhase.Steady, session.CurrentPhase);
        await session.StopAsync();
        Assert.Contains(HeavyWorkloadPhase.Stopped, phases);
        Assert.Equal(HeavyWorkloadPhase.Stopped, session.CurrentPhase);
        Assert.True(workload.StopCalled);
        Assert.True(workload.Disposed);
        Assert.True(telemetry.Disposed);
    }

    [Fact]
    public async Task HighTemperatureIsReportedWithoutAutomaticStop()
    {
        var telemetry = new FakeTelemetryProvider(
            [],
            Sample(1, 500, 149),
            Sample(2, 1_000, 149));
        var workload = new FakeHeavyController([]);
        await using var session = new HeavyLoadMonitorSession(
            workload,
            telemetry,
            FastMonitorOptions());
        var observed = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        session.TelemetryUpdated += sample =>
        {
            if (sample.Sequence == 2)
                observed.TrySetResult();
        };

        await session.StartAsync(CancellationToken.None);
        await observed.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(session.IsRunning);
        Assert.False(workload.StopCalled);
        await session.StopAsync();
    }

    [Fact]
    public async Task InvalidTemperaturePreventsWorkloadStart()
    {
        var telemetry = new FakeTelemetryProvider([], Sample(1, 500, 151));
        var workload = new FakeHeavyController([]);
        await using var session = new HeavyLoadMonitorSession(
            workload,
            telemetry,
            FastMonitorOptions());

        await Assert.ThrowsAsync<SensorException>(() =>
            session.StartAsync(CancellationToken.None));

        Assert.Equal(0, workload.StartCalls);
        Assert.True(workload.StopCalled);
        Assert.True(telemetry.Disposed);
    }

    [Fact]
    public async Task TelemetryTimeoutStopsAndDisposesBothSides()
    {
        var telemetry = new FakeTelemetryProvider([], Sample(1, 500, 65));
        var workload = new FakeHeavyController([]);
        await using var session = new HeavyLoadMonitorSession(
            workload,
            telemetry,
            FastMonitorOptions());
        await session.StartAsync(CancellationToken.None);

        await Assert.ThrowsAsync<BackendException>(async () =>
            await session.Completion);

        Assert.True(workload.StopCalled);
        Assert.True(workload.Disposed);
        Assert.True(telemetry.Disposed);
    }

    [Fact]
    public async Task StaleTelemetryStopsTheWorkload()
    {
        var telemetry = new FakeTelemetryProvider(
            [],
            Sample(1, 500, 65),
            Sample(1, 500, 66));
        var workload = new FakeHeavyController([]);
        await using var session = new HeavyLoadMonitorSession(
            workload,
            telemetry,
            FastMonitorOptions());
        await session.StartAsync(CancellationToken.None);

        await Assert.ThrowsAsync<SensorException>(async () =>
            await session.Completion);

        Assert.True(workload.StopCalled);
    }

    private static HeavyLoadController.HeavyProtocolMessage CreateReadyMessage(
        int workerCount)
    {
        const ulong available = 16UL * 1024 * 1024 * 1024;
        return new HeavyLoadController.HeavyProtocolMessage
        {
            Kind = "ready",
            Profile = HeavyLoadController.ExpectedProfile,
            Revision = HeavyLoadController.ExpectedRevision,
            WorkerCount = workerCount,
            ActiveWorkers = HeavyLoadController.ExpectedActiveWorkers(
                workerCount,
                1),
            AvailablePhysicalBytes = available,
            AllocatedBytes = HeavyLoadController.CalculateExpectedAllocatedBytes(
                available,
                workerCount),
            SharedBytes = HeavyLoadController.ExpectedSharedBytes,
            InstructionSet = "AVX2+FMA3",
            MaximumVectorBits = 256,
            SchedulerPriority = "below_normal",
            WarmupMilliseconds =
                HeavyLoadController.ExpectedWarmupMilliseconds,
            ParentLeaseMilliseconds =
                HeavyLoadController.ExpectedParentLeaseMilliseconds,
            Phase = "warming_up",
        };
    }

    private static HeavyLoadMonitorOptions FastMonitorOptions() => new()
    {
        InitialTelemetryTimeout = TimeSpan.FromSeconds(1),
        TelemetryTimeout = TimeSpan.FromMilliseconds(50),
    };

    private static HeavyWorkloadTelemetrySample Sample(
        long sequence,
        long elapsedMilliseconds,
        double temperature) => new(
            sequence,
            elapsedMilliseconds,
            DateTimeOffset.UtcNow,
            1.15,
            temperature,
            "tctl-tdie");

    private sealed class FakeTelemetryProvider(
        List<string> calls,
        params HeavyWorkloadTelemetrySample[] samples)
        : IHeavyWorkloadTelemetryProvider
    {
        private readonly Queue<HeavyWorkloadTelemetrySample> _samples =
            new(samples);

        public bool Disposed { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls.Add("telemetry_start");
            return Task.CompletedTask;
        }

        public async Task<HeavyWorkloadTelemetrySample> ReadAsync(
            CancellationToken cancellationToken)
        {
            calls.Add("telemetry_read");
            if (_samples.TryDequeue(out var sample))
                return sample;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeHeavyController(List<string> calls)
        : IHeavyWorkloadController
    {
        private readonly TaskCompletionSource _completion = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsRunning { get; private set; }
        public Task Completion => _completion.Task;
        public int StartCalls { get; private set; }
        public bool StopCalled { get; private set; }
        public bool Disposed { get; private set; }

        public event Action<HeavyWorkloadProgress>? ProgressUpdated;

        public void ReportPhase(HeavyWorkloadPhase phase) =>
            ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
                phase,
                16,
                phase == HeavyWorkloadPhase.Stopped ? 0 : 16,
                1,
                10_000,
                10_000,
                0));

        public Task StartAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls.Add("workload_start");
            StartCalls++;
            IsRunning = true;
            ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
                HeavyWorkloadPhase.WarmingUp,
                16,
                4,
                1,
                0,
                0,
                0));
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            calls.Add("workload_stop");
            StopCalled = true;
            IsRunning = false;
            ProgressUpdated?.Invoke(new HeavyWorkloadProgress(
                HeavyWorkloadPhase.Stopped,
                16,
                0,
                1,
                1,
                1,
                0));
            _completion.TrySetResult();
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            IsRunning = false;
            _completion.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
