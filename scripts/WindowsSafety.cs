// SPDX-License-Identifier: GPL-3.0-only
// Run only through scripts/check_windows_safety.py. No SMU, drivers or workload processes.
using System.IO;
using CurveAlign.App.Presentation;
using CurveAlign.App.Startup;
using CurveAlign.Core;
using CurveAlign.Calculation.Engine;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Domain;
using CurveAlign.Core.Application;
using CurveAlign.Infrastructure.Execution;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Workload;

static void Expect(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
}

try
{
    await RunTests();
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}

static async Task RunTests()
{
    var isolated = Path.Combine(AppContext.BaseDirectory, "synthetic", "CurveAlign", "Local");
    Expect(LocalPaths.Root == isolated && !Directory.Exists(isolated), "new isolated data directory");
    // Check task XML and snapshot identity without registering a task or touching hardware.
    var install = Path.Combine(isolated, "Test Install");
    var program = WindowsStartupTaskManager.ExecutablePath(install);
    var previous = Path.Combine(install, "CurveAlign.exe");
    Expect(Path.GetFileName(program) == "AMD-Ryzen-CurveAlign.exe" &&
        ProductInfo.Name == "CurveAlign", "renamed host with stable report identifier");
    var task = WindowsStartupTaskManager.BuildTaskXml(program);
    Expect(WindowsStartupTaskManager.ParseTaskXml(task, program).IsOperational, "new startup executable");
    Expect(!WindowsStartupTaskManager.ParseTaskXml(
        WindowsStartupTaskManager.BuildTaskXml(previous), program).IsOperational, "old startup task rejected");
    Expect(WindowsStartupTaskManager.MatchesInstallation(program.ToUpperInvariant(), install) &&
        !WindowsStartupTaskManager.MatchesInstallation(previous, install) &&
        !WindowsStartupTaskManager.MatchesInstallation(program, isolated) &&
        !WindowsStartupTaskManager.MatchesInstallation(null, install), "startup snapshot installation identity");
    LocalPaths.Prepare();
    var environment = new string('A', 64);
    var topology = new string('B', 64);
    const ulong minimum = 2560UL * 1024 * 1024;
    Expect(HeavyLoadController.CalculateExpectedAllocatedBytes(minimum, 8) == 128UL * 1024 * 1024,
        "minimum memory accepted");
    try
    {
        HeavyLoadController.CalculateExpectedAllocatedBytes(minimum - 1, 8);
        throw new Exception("Insufficient memory accepted.");
    }
    catch (InvalidOperationException) { Console.WriteLine("PASS insufficient memory"); }

    var store = new LastAppliedConfigurationStore(LocalPaths.LastApplied);
    var saved = new AppliedConfiguration
    {
        CpuManufacturer = "AuthenticAMD", CpuModel = "Ryzen 7 9800X3D",
        EnvironmentId = environment, PhysicalCoreCount = 2, LogicalProcessorCount = 4, CcdCount = 1,
        Offsets = new Dictionary<int, int> { [0] = -2, [1] = 0 },
        CoreToCcd = new Dictionary<int, int> { [0] = 0, [1] = 0 },
        FmaxMhz = 5200, ApplyFmax = true,
    };
    foreach (var existing in new[] { false, true })
    {
        if (existing) await store.SaveAsync(saved, CancellationToken.None);
        try
        {
            await store.SaveWithBootUpdateAsync(saved with { FmaxMhz = 5225 },
                _ => throw new IOException("Synthetic boot save failure."), CancellationToken.None);
            throw new Exception("Boot save failure ignored.");
        }
        catch (IOException)
        {
            var actual = await store.LoadAsync(CancellationToken.None);
            Expect(existing ? actual?.FmaxMhz == 5200 : actual is null, "undo linked cache update " + existing);
        }
    }

    foreach (var scenario in new[] {
        "original", "standard", "split", "sweep", "dual", "ranking", "keep", "cancel-prompt", "timeout",
        "cancel-window", "sensor", "drift", "stale", "retry", "cancel-terminal", "cancel-standard",
        "invalid", "preset", "stop-failure", "unverified"
    })
    {
        var dual = scenario == "dual";
        var sweep = scenario is "sweep" or "dual";
        var search = scenario is "keep" or "cancel-prompt" or "timeout";
        var model = dual ? "Ryzen 9 9950X" : "Ryzen 7 9800X3D";
        var catalogFmax = StandardFmaxLookup.Resolve(model).FmaxMhz!.Value;
        var atCatalog = scenario is "original" or "cancel-terminal" or "stop-failure" or "unverified";
        var cores = Enumerable.Range(0, dual ? 4 : 2)
            .Select(i => new CalculationCore(i, i / 2, [2 * i, 2 * i + 1], 1 + i % 2, i == 0, i == 1))
            .ToArray();
        var initial = new CalculationHardwareState(
            cores.ToDictionary(c => c.PhysicalCoreId, c => c.PhysicalCoreId == 0 ? 3 : -4),
            atCatalog ? catalogFmax : 5200);
        var cpu = new CalculationCpu(model,
            dual ? 2 : 1, cores.Length, cores.Length * 2, cores);
        var req = new CalculationStartRequest(Guid.NewGuid().ToString(),
            search ? CalculationMode.VoltageLimit : CalculationMode.Alignment, cpu, initial,
            new(-40, 3000, 500, 100, 1500, 15, 10000, scenario == "ranking", true),
            sweep);
        using var cancel = new CancellationTokenSource();
        var ports = new MemoryPorts(req, scenario, cancel);
        if (scenario == "preset")
        {
            var change = new Dictionary<int, int> { [0] = -5, [1] = -6 };
            try
            {
                await HardwareConfigurationApplier.ApplyAsync(ports, change, ports, 5225, cancel.Token,
                    beforeWrite: (co, mhz) => LocalHistory.BeginVerifiedChange(
                        "preset", change, initial.FmaxMhz, co, mhz));
                throw new Exception("Changed offsets accepted.");
            }
            catch (InvalidOperationException)
            {
                Expect(ports.Writes == 0 && !LocalHistory.RequiresReview, "CO drift before confirmation");
            }
            try
            {
                await HardwareConfigurationApplier.ApplyFmaxAsync(ports, 5225, cancel.Token,
                    mhz => LocalHistory.BeginVerifiedChange("fmax", null, 5250, null, mhz));
                throw new Exception("Changed FMax accepted.");
            }
            catch (InvalidOperationException)
            {
                Expect(ports.Writes == 0 && !LocalHistory.RequiresReview, "FMax drift before confirmation");
            }
            try
            {
                await HardwareConfigurationApplier.ApplyAsync(ports, initial.Offsets, ports, 5225, cancel.Token);
                throw new Exception("A positive target escaped validation.");
            }
            catch (ArgumentOutOfRangeException) { Expect(ports.Writes == 0, "reject positive target"); }
            try
            {
                await HardwareConfigurationApplier.ApplyAsync(ports, change, ports, 5225, cancel.Token,
                    (_, _) => throw new IOException("Synthetic write failure."));
                throw new Exception("Save failure ignored.");
            }
            catch (HardwareConfigurationApplyException ex)
            {
                Expect(ex.RollbackSucceeded && ex.InnerException is IOException && ports.Writes == 4 &&
                    ports.Offsets[0] == 3 && ports.Offsets[1] == -4 && ports.Fmax == initial.FmaxMhz,
                    "failed preset save restores positive baseline and FMax");
            }
            ports.DriftAfterFmax = true;
            try
            {
                await HardwareConfigurationApplier.ApplyAsync(ports, change, ports, 5225, cancel.Token);
                throw new Exception("CO drift during FMax write accepted.");
            }
            catch (HardwareConfigurationApplyException ex)
            {
                Expect(ex.RollbackSucceeded && ports.Offsets[0] == 3 && ports.Fmax == initial.FmaxMhz,
                    "CO verified again after FMax");
            }
            continue;
        }
        var executor = new CalculationHardwareExecutor(ports, ports, ports, ports,
            (_, _) => Task.CompletedTask, scenario == "split" ? null : ports);
        var prompts = 0;
        Task<bool> Answer(AwaitUserDecisionDecision prompt, CancellationToken token)
        {
            prompts++;
            if (scenario == "cancel-prompt")
            {
                cancel.Cancel();
                throw new OperationCanceledException(token);
            }
            if (scenario == "timeout")
            {
                var now = DateTimeOffset.UtcNow;
                Expect(CalculationActionDeadlinePolicy.GetEvidenceDeadline(prompt, now) == now.AddMinutes(10),
                    "dialog deadline");
                // Simulate expiry without changing the production clock or waiting ten minutes.
                throw new OperationCanceledException(token);
            }
            return Task.FromResult(false);
        }
        CalculationExecutionResult? result = null;
        Exception? failure = null;
        try
        {
            result = await executor.RunAsync(req, environment, topology, DateTimeOffset.UtcNow,
                Answer, ports, cancel.Token);
        }
        catch (Exception ex) { failure = ex; }

        Expect(!ports.IsRunning, scenario + " workload stopped");
        if (scenario == "stale")
        {
            Expect(failure is ArgumentException && ports.Writes == 0 && !LocalHistory.RequiresReview,
                "pre-run drift rejected before writes");
            continue;
        }
        if (scenario == "stop-failure")
        {
            Expect(failure is CalculationRecoveryException && LocalHistory.RequiresReview &&
                ports.FinalReads == 1 && ports.Offsets[0] == 3 && ports.Fmax == initial.FmaxMhz,
                "stop error blocks completion without rewriting a verified state");
            LocalHistory.ArchiveAfterReview();
            continue;
        }
        if (scenario == "unverified")
        {
            Expect(failure is CalculationRecoveryException && LocalHistory.RequiresReview &&
                ports.FinalReads == 2, "unverified recovery stays blocked");
            try
            {
                LocalHistory.RequireClear();
                throw new Exception("Missing recovery gate.");
            }
            catch (InvalidOperationException) { Console.WriteLine("PASS recovery gate"); }
            LocalHistory.ArchiveAfterReview();
            continue;
        }
        var expectedFmax = result is { Result.ResultCode: null } ? catalogFmax : initial.FmaxMhz;
        Expect(ports.Offsets.OrderBy(p => p.Key).SequenceEqual(initial.Offsets.OrderBy(p => p.Key)) &&
            ports.Fmax == expectedFmax && !LocalHistory.RequiresReview, scenario + " restored");
        if (scenario is "cancel-terminal" or "cancel-standard")
        {
            Expect(failure is OperationCanceledException &&
                ports.FinalReads == (atCatalog ? 1 : 2), scenario + " cancellation during restore");
            continue;
        }
        if (scenario is "cancel-prompt" or "timeout" or "cancel-window" or "sensor" or "drift")
        {
            Expect(scenario switch
            {
                "sensor" => failure is SensorException,
                "drift" => failure is InvalidOperationException,
                _ => failure is OperationCanceledException,
            }, scenario + " expected exception " + failure?.GetType().Name);
            var status = LocalHistory.ReadSession(req.SessionId).Session.Status;
            Expect(status == (scenario switch
            {
                "timeout" => "timeout",
                "cancel-prompt" or "cancel-window" => "cancelled",
                _ => "aborted",
            }), scenario + " audit state");
            Expect(ports.FinalReads == 1 && (!search || prompts == 1), scenario + " independent verification");
            continue;
        }
        if (failure is not null) throw new Exception(scenario, failure);
        var archive = LocalHistory.ReadSession(req.SessionId);
        if (scenario == "invalid")
        {
            Expect(result?.Result.ResultCode == CalculationEngine.AllZeroAlignmentResultCode &&
                archive.Session.Status == "invalid" && archive.Session.LinkedProfiles == 0,
                "invalid results restore original hardware");
            continue;
        }
        Expect(result is { Result.ResultCode: null } && result.RestoredFmaxMhz == expectedFmax &&
            archive.Session.RestoredFmaxMhz == expectedFmax, scenario + " recorded target");
        if (scenario != "split")
            Expect(ports.FinalReads == (scenario == "retry" ? 2 : 1), scenario + " final read count");
        if (scenario is "standard" or "original")
        {
            var session = MainViewModel.ConvertResult(result!, req,
                new CpuInfo("AuthenticAMD", cpu.Model, cpu.PhysicalCoreCount, cpu.LogicalProcessorCount, true),
                new SensorOption("test", "", "", "", null));
            Expect(session.FmaxRestoreSource == "local_catalog" &&
                session.RestoredFmaxMhz == expectedFmax && session.RestoredOriginalHardwareState == atCatalog,
                scenario + " report target");
            var blocked = Path.Combine(isolated, "obstruction");
            File.WriteAllText(blocked, "fixture");
            var writes = ports.Writes;
            try
            {
                await ReportWriter.WriteBundleAsync(session, blocked, null, CancellationToken.None);
                throw new Exception("Unexpected export success.");
            }
            catch (IOException)
            {
                Expect(!LocalHistory.RequiresReview && LocalHistory.ReadSession(req.SessionId).Session.Status == "complete",
                    scenario + " failed export retains history");
            }
            var files = await ReportWriter.WriteBundleAsync(session, Path.Combine(isolated, scenario),
                null, CancellationToken.None);
            Expect(File.Exists(files.Json) && File.Exists(files.SamplesCsv) && writes == ports.Writes,
                scenario + " subsequent export without hardware");
        }
        if (search) Expect(prompts == 1, "stop search and keep");
        if (sweep)
        {
            var steps = archive.Steps.Count(s => s.Decision is MeasureVoltageWindowDecision m &&
                m.Progress.StageCode == "curve_sweep");
            Expect(archive.Session.Checkpoints == 68 && steps == 136 * cpu.CcdCount,
                scenario + " windows and checkpoints");
            var rebuilt = LocalHistory.Tuning(cpu.Model, environment, topology, cpu.PhysicalCoreCount,
                cpu.CcdCount, catalogFmax);
            Expect(rebuilt.CurveSet?.Aligned.Points.Count == 17, scenario + " curve rebuild");
            var wrong = LocalHistory.Tuning(cpu.Model, environment, topology, cpu.PhysicalCoreCount,
                cpu.CcdCount, initial.FmaxMhz);
            Expect(wrong.CurveSet == null, scenario + " no off-grid curves");
        }
    }
    Expect(!File.Exists(LocalPaths.Boot) && !LocalHistory.RequiresReview, "no startup state");
}

sealed class MemoryPorts(CalculationStartRequest start, string scenario, CancellationTokenSource cancel)
    : ICurveOptimizerBackend, IFrequencyLimitBackend, ICombinedHardwareStateBackend,
      IVoltageProvider, IWorkloadController, IProgress<DecisionProgress>
{
    private int _core;
    private long _time;
    public bool DriftAfterFmax { get; set; }
    public int Writes { get; private set; }
    public int FinalReads { get; private set; }
    public Dictionary<int, int> Offsets { get; private set; } = start.InitialHardware.Offsets.ToDictionary();
    public int Fmax { get; private set; } = start.InitialHardware.FmaxMhz + (scenario == "stale" ? 25 : 0);
    public bool IsRunning { get; private set; }

    public void Report(DecisionProgress p) => _core = p.PhysicalCoreId ?? 0;
    public Task<CoreTopology> GetEnabledCoreMappingAsync(CancellationToken ct) =>
        Task.FromResult(CoreTopology.Create(start.Cpu.Cores.ToDictionary(
            c => c.PhysicalCoreId, c => c.LogicalProcessorIds.AsEnumerable())));
    public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<int, int>>(Offsets.ToDictionary());
    public Task SetOffsetsAsync(IReadOnlyDictionary<int, int> offsets, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Offsets = offsets.ToDictionary();
        Writes++;
        return Task.CompletedTask;
    }
    public Task VerifyOffsetsAsync(IReadOnlyDictionary<int, int> offsets, CancellationToken ct) =>
        offsets.Count == Offsets.Count && offsets.All(pair => Offsets[pair.Key] == pair.Value)
            ? Task.CompletedTask : throw new InvalidOperationException("Verification mismatch.");
    public Task<int> GetFmaxAsync(CancellationToken ct) => Task.FromResult(Fmax);
    public Task SetFmaxAsync(int mhz, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Fmax = mhz;
        if (DriftAfterFmax)
        {
            Offsets[0]++;
            DriftAfterFmax = false;
        }
        Writes++;
        return Task.CompletedTask;
    }
    public Task<HardwareControlState> ReadHardwareStateAsync(CancellationToken ct)
    {
        var fmax = Fmax;
        // The positive initial offset distinguishes restoration from every measurement.
        if (Writes > 0 && Offsets[0] > 0)
        {
            FinalReads++;
            if (scenario is "cancel-terminal" or "cancel-standard") cancel.Cancel();
            if (scenario == "unverified" || (scenario == "retry" && FinalReads == 1)) fmax += 25;
        }
        else if (scenario == "drift" && _time != 0) fmax += 25;
        return Task.FromResult(new HardwareControlState(Offsets.ToDictionary(), fmax));
    }
    public async Task<HardwareControlState> ApplyAndReadHardwareStateAsync(
        IReadOnlyDictionary<int, int>? offsets, int? mhz, CancellationToken ct)
    {
        if (offsets != null) await SetOffsetsAsync(offsets, ct);
        if (mhz != null) await SetFmaxAsync(mhz.Value, ct);
        return new HardwareControlState(Offsets.ToDictionary(), Fmax);
    }
    public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(CancellationToken ct) =>
        throw new NotSupportedException();
    public Task SelectSensorAsync(string id, CancellationToken ct) => throw new NotSupportedException();
    public Task<long> PrepareMeasurementWindowAsync(CancellationToken ct) => Task.FromResult(_time);
    public Task<VoltageSample> ReadVoltageAsync(CancellationToken ct)
    {
        if (scenario == "cancel-window") cancel.Cancel();
        ct.ThrowIfCancellationRequested();
        if (scenario == "sensor") throw new SensorException("Synthetic sensor loss.");
        _time += 100_000_000;
        return Task.FromResult(new VoltageSample(_time, DateTimeOffset.UtcNow,
            1.1 + (scenario == "invalid" ? 0 : _core * 0.025) + Offsets[_core] * 0.005, "test", "memory"));
    }
    public Task StartAsync(int id, CancellationToken ct)
    {
        IsRunning = true;
        return Task.CompletedTask;
    }
    public Task StopAsync(CancellationToken ct)
    {
        IsRunning = false;
        if (scenario == "stop-failure" && Writes > 0)
            throw new InvalidOperationException("Synthetic workload stop failure.");
        return Task.CompletedTask;
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
