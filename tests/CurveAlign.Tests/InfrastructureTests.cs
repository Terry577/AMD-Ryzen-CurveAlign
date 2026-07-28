using System.Text.Json;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Application;
using CurveAlign.Core.Configuration;
using CurveAlign.Core.Domain;
using CurveAlign.Infrastructure.Mock;
using CurveAlign.Infrastructure.Logging;
using CurveAlign.Infrastructure.Persistence;
using CurveAlign.Infrastructure.Processes;
using CurveAlign.Infrastructure.Sensors;
using CurveAlign.Infrastructure.Smu;
using CurveAlign.Infrastructure.Topology;
using CurveAlign.Infrastructure.Diagnostics;
using CurveAlign.Infrastructure.Deployment;
using System.Runtime.InteropServices;

namespace CurveAlign.Tests;

public sealed class InfrastructureTests : IDisposable
{
    private readonly string _temporaryDirectory =
        Path.Combine(Path.GetTempPath(), "CurveAlign.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ChildProcessesAreAlwaysStartedWithoutAVisibleConsole()
    {
        var startInfo = ProcessRunner.CreateStartInfo("helper.exe", ["enumerate"]);

        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, startInfo.WindowStyle);
        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
    }

    [Fact]
    public void ChildProcessesUseThePrivateDotnetRuntimeWhenProvided()
    {
        var runtimeRoot = Path.Combine(_temporaryDirectory, "runtime");
        Directory.CreateDirectory(runtimeRoot);
        File.WriteAllText(Path.Combine(runtimeRoot, "dotnet.exe"), "");

        var startInfo = ProcessRunner.CreateStartInfo(
            "helper.exe",
            ["enumerate"],
            runtimeRoot);

        Assert.Equal(Path.GetFullPath(runtimeRoot), startInfo.Environment["DOTNET_ROOT"]);
        Assert.Equal(Path.GetFullPath(runtimeRoot), startInfo.Environment["DOTNET_ROOT_X64"]);
        Assert.Equal("0", startInfo.Environment["DOTNET_MULTILEVEL_LOOKUP"]);
    }

    [Fact]
    public void EmbeddedComponentsAreVerifiedAndTamperingIsRepaired()
    {
        var cacheRoot = Path.Combine(_temporaryDirectory, "components");
        using var bundle = CreateComponentBundle(
            ("runtime/dotnet.exe", "runtime"),
            ("runtime/host/fxr/8.0.29/hostfxr.dll", "host"),
            ("sensor-helper/CurveAlign.SensorHelper.exe", "sensor"));

        var first = ComponentDeployment.Deploy(bundle, cacheRoot);
        var sensorPath = Path.Combine(
            first.ComponentRoot,
            "sensor-helper",
            "CurveAlign.SensorHelper.exe");
        Assert.True(first.IsEmbeddedBundle);
        Assert.Equal("sensor", File.ReadAllText(sensorPath));

        File.WriteAllText(sensorPath, "tampered");
        File.WriteAllText(Path.Combine(first.ComponentRoot, "unexpected.dll"), "unexpected");
        var repaired = ComponentDeployment.Deploy(bundle, cacheRoot);

        Assert.Equal(first.ComponentRoot, repaired.ComponentRoot);
        Assert.Equal("sensor", File.ReadAllText(sensorPath));
        Assert.False(File.Exists(Path.Combine(first.ComponentRoot, "unexpected.dll")));
    }

    [Fact]
    public void EmbeddedComponentsRejectPathsOutsideTheCache()
    {
        using var bundle = CreateComponentBundle(
            ("runtime/dotnet.exe", "runtime"),
            ("runtime/host/fxr/8.0.29/hostfxr.dll", "host"),
            ("../outside.exe", "escape"));

        Assert.Throws<InvalidDataException>(() =>
            ComponentDeployment.Deploy(
                bundle,
                Path.Combine(_temporaryDirectory, "components")));
        Assert.False(File.Exists(Path.Combine(_temporaryDirectory, "outside.exe")));
    }

    [Theory]
    [InlineData(Architecture.X64, 10, false, true)]
    [InlineData(Architecture.Arm64, 10, false, false)]
    [InlineData(Architecture.X64, 6, false, false)]
    [InlineData(Architecture.X64, 10, true, false)]
    public void HardwareModeOnlySupportsWindowsClientX64(
        Architecture architecture,
        int majorVersion,
        bool isServer,
        bool expected)
    {
        Assert.Equal(
            expected,
            WindowsSystemProbe.IsSupportedWindows(
                true,
                architecture,
                new Version(majorVersion, 0),
                isServer));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(16, true)]
    public void HardwareModeRequiresAtLeastTwoPhysicalCores(int count, bool expected) =>
        Assert.Equal(expected, WindowsSystemProbe.HasMinimumPhysicalCoreCount(count));

    [Theory]
    [InlineData(true, "AMD Ryzen 9 9950X 16-Core Processor", true)]
    [InlineData(true, "AMD Ryzen Threadripper PRO 7995WX", true)]
    [InlineData(true, "AMD EPYC 9654", false)]
    [InlineData(true, "AMD Athlon 3000G", false)]
    [InlineData(false, "AMD Ryzen 9 9950X", false)]
    public void HardwareModeRequiresRyzenBrand(
        bool isAmd,
        string model,
        bool expected) =>
        Assert.Equal(expected, WindowsSystemProbe.IsRyzenProcessor(isAmd, model));

    [Fact]
    public void RankingEnvironmentIdentityChangesWithMachineOrTopology()
    {
        var original = WindowsSystemProbe.CreateEnvironmentIdentity(
            "machine-a",
            "AuthenticAMD",
            "AMD Ryzen 9 9950X",
            16,
            32);
        var same = WindowsSystemProbe.CreateEnvironmentIdentity(
            "machine-a",
            "AuthenticAMD",
            "AMD Ryzen 9 9950X",
            16,
            32);
        var otherMachine = WindowsSystemProbe.CreateEnvironmentIdentity(
            "machine-b",
            "AuthenticAMD",
            "AMD Ryzen 9 9950X",
            16,
            32);
        var otherTopology = WindowsSystemProbe.CreateEnvironmentIdentity(
            "machine-a",
            "AuthenticAMD",
            "AMD Ryzen 9 9950X",
            12,
            24);

        Assert.Equal(64, original.Length);
        Assert.Equal(original, same);
        Assert.NotEqual(original, otherMachine);
        Assert.NotEqual(original, otherTopology);
    }

    [Fact]
    public void ProcessorCoreRecordsAreCanonicalizedByLogicalProcessorOrder()
    {
        var laterCore = ProcessorCoreRecord(0b1100, 0);
        var earlierCore = ProcessorCoreRecord(0b0011, 0);
        var cores = WindowsSystemProbe.ParseProcessorCores(
            [.. laterCore, .. earlierCore],
            [4]);

        Assert.Equal([0, 1], cores.Select(core => core.PhysicalCoreId));
        Assert.Equal([0, 1], cores[0].LogicalProcessors.Select(item => item.GlobalId));
        Assert.Equal([2, 3], cores[1].LogicalProcessors.Select(item => item.GlobalId));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65)]
    public void ProcessorCoreParserRejectsInvalidGroupSize(int activeProcessorCount) =>
        Assert.Throws<InvalidDataException>(() =>
            WindowsSystemProbe.ParseProcessorCores(
                ProcessorCoreRecord(1, 0),
                [activeProcessorCount]));

    [Fact]
    public void CoreTopologyRejectsGapsAndDuplicateLogicalProcessors()
    {
        Assert.Throws<ArgumentException>(() => CoreTopology.Create(
            new Dictionary<int, IEnumerable<int>>
            {
                [0] = [0, 1],
                [2] = [2, 3],
            }));
        Assert.Throws<ArgumentException>(() => CoreTopology.Create(
            new Dictionary<int, IEnumerable<int>>
            {
                [0] = [0, 1],
                [1] = [1, 2],
            }));
    }

    [Fact]
    public void ParsesUniqueNumaNodeIdentifiers()
    {
        var bytes = new byte[24];
        BitConverter.GetBytes(1u).CopyTo(bytes, 0);
        BitConverter.GetBytes(12u).CopyTo(bytes, 4);
        BitConverter.GetBytes(3u).CopyTo(bytes, 8);
        BitConverter.GetBytes(1u).CopyTo(bytes, 12);
        BitConverter.GetBytes(12u).CopyTo(bytes, 16);
        BitConverter.GetBytes(1u).CopyTo(bytes, 20);

        Assert.Equal([1, 3], WindowsSystemProbe.ParseNumaNodes(bytes));
    }

    [Fact]
    public void ParsesArcaOffsetCsv()
    {
        Assert.Equal([0, -1, -30, -50], SmuOutputParser.ParseOffsets("0,-1,-30,-50\r\n"));
    }

    [Fact]
    public void ArcaOffsetParserRejectsAdditionalOutput() =>
        Assert.Throws<BackendException>(() => SmuOutputParser.ParseOffsets("heading\n0,-1\n"));

    [Fact]
    public void ParsesLegacyOffsetHeading()
    {
        Assert.Equal(
            [0, -4, -12],
            SmuOutputParser.ParseLegacyOffsets("Current PBO offsets:\r\n0,-4,-12\r\n"));
    }

    [Fact]
    public void ParsesCanonicalFmax()
    {
        Assert.Equal(5250, SmuOutputParser.ParseFmax("Current FMax: 5250 MHz.\r\n"));
    }

    [Fact]
    public void FmaxParserRejectsNonTwentyFiveMhzStep() =>
        Assert.Throws<BackendException>(
            () => SmuOutputParser.ParseFmax("Current FMax: 5233 MHz.\n"));

    [Fact]
    public void ParsesArcaHardwareInformationContract()
    {
        var hardware = ArcaHardwareInfoParser.Parse("""
            CPU        AMD Ryzen 7 9800X3D 8-Core Processor
            CPUID      B40F40 (GraniteRidge)
            Model      44
            Package    FPX
            Config     1 CCD / 1 CCX / 8 physical cores
            MB Vendor  Micro-Star International Co., Ltd.
            MB Model   MPG X870I EDGE TI EVO WIFI (MS-7E50)
            BIOS       1.A32
            Firmware   0B404035
            SMU        98.83.0
            """);

        Assert.Equal("AMD Ryzen 7 9800X3D 8-Core Processor", hardware.Cpu);
        Assert.Equal("B40F40 (GraniteRidge)", hardware.Cpuid);
        Assert.Equal("44", hardware.Model);
        Assert.Equal("FPX", hardware.Package);
        Assert.Equal("1 CCD / 1 CCX / 8 physical cores", hardware.Configuration);
        Assert.Equal("Micro-Star International Co., Ltd.", hardware.MotherboardVendor);
        Assert.Equal("MPG X870I EDGE TI EVO WIFI (MS-7E50)", hardware.MotherboardModel);
        Assert.Equal("1.A32", hardware.Bios);
        Assert.Equal("0B404035", hardware.Firmware);
        Assert.Equal("98.83.0", hardware.Smu);
    }

    [Fact]
    public void ArcaHardwareInformationAcceptsExplicitUnavailableValues()
    {
        var hardware = ArcaHardwareInfoParser.Parse("""
            CPU AMD Ryzen
            CPUID N/A
            Model N/A
            Package N/A
            Config N/A
            MB Vendor N/A
            MB Model N/A
            BIOS N/A
            Firmware N/A
            SMU N/A
            """);

        Assert.Equal("N/A", hardware.Bios);
        Assert.Equal("N/A", hardware.Firmware);
        Assert.Equal("N/A", hardware.MotherboardModel);
    }

    [Theory]
    [InlineData("CPU AMD Ryzen\n")]
    [InlineData("""
        CPU AMD Ryzen
        CPU AMD Ryzen
        CPUID N/A
        Model N/A
        Package N/A
        Config N/A
        MB Vendor N/A
        MB Model N/A
        BIOS N/A
        Firmware N/A
        SMU N/A
        """)]
    [InlineData("""
        CPU AMD Ryzen
        CPUID N/A
        Model N/A
        Package N/A
        Config N/A
        MB Vendor N/A
        MB Model N/A
        BIOS N/A
        Firmware N/A
        SMU N/A
        Extra unsupported
        """)]
    public void RejectsIncompleteDuplicateOrUnknownArcaHardwareInformation(string output) =>
        Assert.Throws<BackendException>(() => ArcaHardwareInfoParser.Parse(output));

    [Fact]
    public async Task HardwareInformationIsCapturedOnceAndStoredAsLocalSnakeCaseJson()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "hardware-info.json");
        var provider = new CountingHardwareInfoProvider(SampleHardwareInfo());
        var cache = new HardwareInfoCache(new HardwareInfoStore(path), provider);

        var first = await cache.EnsureCurrentAsync(true, CancellationToken.None);
        var second = await cache.EnsureCurrentAsync(true, CancellationToken.None);
        var json = await File.ReadAllTextAsync(path);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.Equal(1, provider.CaptureCount);
        Assert.Contains("\"schema_version\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"captured_at_utc\"", json, StringComparison.Ordinal);
        Assert.Contains("\"motherboard_vendor\"", json, StringComparison.Ordinal);
        Assert.Contains("\"version\": \"0.3.1\"", json, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_temporaryDirectory, "*.tmp"));
    }

    [Fact]
    public async Task HardwareInformationRefreshesWhenThePinnedSourceVersionChanges()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "hardware-info.json");
        var store = new HardwareInfoStore(path);
        var stale = SampleHardwareInfo() with
        {
            Source = new HardwareInfoSource
            {
                Backend = HardwareInfoSnapshot.CurrentBackend,
                Version = "0.3.0",
                Command = HardwareInfoSnapshot.CurrentCommand,
            },
        };
        await store.SaveAsync(stale, CancellationToken.None);
        var provider = new CountingHardwareInfoProvider(SampleHardwareInfo());
        var cache = new HardwareInfoCache(store, provider);

        var current = await cache.EnsureCurrentAsync(true, CancellationToken.None);

        Assert.NotNull(current);
        Assert.True(current.IsCurrent);
        Assert.Equal(1, provider.CaptureCount);
    }

    [Fact]
    public async Task FailedHardwareRefreshPreservesTheLastSuccessfulCache()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "hardware-info.json");
        var store = new HardwareInfoStore(path);
        var original = SampleHardwareInfo();
        await store.SaveAsync(original, CancellationToken.None);
        var before = await File.ReadAllTextAsync(path);
        var cache = new HardwareInfoCache(
            store,
            new CountingHardwareInfoProvider(
                new BackendException("probe failed")));

        _ = await cache.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<BackendException>(() =>
            cache.RefreshAsync(CancellationToken.None));

        Assert.Equal(original, cache.Current);
        Assert.Equal(before, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void ParsesMappedPhysicalCoreStatuses()
    {
        const string output = """
            Physical core 0: Enabled (enabled core 0)
            Physical core 1: Disabled
            Physical core 2: Enabled (enabled core 1)
            """;
        var statuses = ParseArcaCoreStatuses(output);
        Assert.True(statuses[0]);
        Assert.False(statuses[1]);
        Assert.True(statuses[2]);
    }

    [Fact]
    public void ValidatesDisabledPhysicalSlotWithCompactEnabledCoreMapping()
    {
        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var enabled = ParseArcaCoreLayout("""
            Physical core 0: Enabled (enabled core 0)
            Physical core 1: Disabled
            Physical core 2: Enabled (enabled core 1)
            """);
        var physical = ParseArcaCoreLayout("""
            Physical core 0: Enabled
            Physical core 1: Enabled
            Physical core 2: Enabled
            """);

        var validation = ValidateArcaTopology(
            topology,
            2,
            enabled,
            physical);

        Assert.Equal(2, validation.EnabledCoreCount);
        Assert.Equal(2, validation.EnabledCoreToPhysicalCore[1]);
    }

    [Fact]
    public void RejectsMissingOrMismatchedEnabledCoreMapping()
    {
        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var missingMapping = ParseArcaCoreLayout(
            "Physical core 0: Enabled\nPhysical core 1: Enabled\n");
        var physical = ParseArcaCoreLayout(
            "Physical core 0: Enabled\nPhysical core 1: Enabled\n");

        Assert.Throws<BackendException>(() => ValidateArcaTopology(
            topology,
            2,
            missingMapping,
            physical));
        Assert.Throws<BackendException>(() => ValidateArcaTopology(
            topology,
            1,
            missingMapping,
            physical));
    }

    [Fact]
    public void ParsesLegacyCoreStatuses()
    {
        var statuses = SmuOutputParser.ParseCoreStatuses(
            "Core 0: Enabled\nCore 1: Disabled\n",
            legacy: true);
        Assert.True(statuses[0]);
        Assert.False(statuses[1]);
    }

    [Fact]
    public void SensorProtocolParsesDescriptionAndVoltage()
    {
        var sensor = SensorProtocol.ParseSensor(
            """{"kind":"sensor","hardware_id":"/cpu","sensor_id":"/cpu/0","hardware_name":"CPU","hardware_type":"Cpu","sensor_name":"Vcore","sensor_type":"Voltage","value":1.2,"update_sequence":1,"voltage_candidate":true}""");
        var sample = SensorProtocol.ParseVoltage(
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/0","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""",
            sensor.SensorId);
        Assert.Equal("/cpu/0", sensor.SensorId);
        Assert.Equal("/cpu", sensor.HardwareId);
        Assert.True(sensor.VoltageCandidate);
        Assert.Equal(1.225, sample.VoltageV, 6);
        Assert.Equal(1, sample.Sequence);
        Assert.Equal(TimeSpan.Zero, sample.WallTimeUtc.Offset);
    }

    [Fact]
    public void SensorProtocolRejectsWrongSensorAndIncompleteSequenceMetadata()
    {
        const string wrongSensor =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/1","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""";
        const string missingSequence =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sensor_id":"/cpu/0","update_sequence":1,"voltage_v":1.225,"value_changed":true}""";

        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(wrongSensor, "/cpu/0"));
        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(missingSequence, "/cpu/0"));
    }

    [Fact]
    public void SensorProtocolRequiresExplicitWallClockTimezone()
    {
        const string line =
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00","sensor_id":"/cpu/0","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""";

        Assert.Throws<SensorException>(() => SensorProtocol.ParseVoltage(line, "/cpu/0"));
    }

    [Fact]
    public void SensorDiagnosticsSeparatePollingFromValueRefresh()
    {
        var samples = Enumerable.Range(1, 8)
            .Select(index => new VoltageSample(
                index * 150_000_000L,
                DateTimeOffset.UnixEpoch.AddMilliseconds(index * 150),
                1.2 + index % 2 * 0.001,
                "/cpu/0",
                "sensor_helper")
            {
                Sequence = index,
                UpdateSequence = index,
                ValueChanged = true,
            })
            .ToArray();

        var summary = SensorDiagnostics.Analyze(samples, 150);

        Assert.Equal(DiagnosticStatus.Pass, summary.PollingStatus);
        Assert.Equal(DiagnosticStatus.Pass, summary.RefreshStatus);
        Assert.Equal(0, summary.LostSequenceCount);
        Assert.Equal(7, summary.ValueChangeCount);
    }

    [Fact]
    public void SensorDiagnosticsRejectSequenceLoss()
    {
        var samples = new[]
        {
            DiagnosticSample(1, 150, 1.2),
            DiagnosticSample(3, 300, 1.201),
        };

        var summary = SensorDiagnostics.Analyze(samples, 150);

        Assert.Equal(DiagnosticStatus.Fail, summary.PollingStatus);
        Assert.Equal(1, summary.LostSequenceCount);
    }

    [Fact]
    public void UnifiedDiagnosticConclusionRequiresEveryCriticalPass()
    {
        var checks = new Dictionary<string, DiagnosticStatus>
        {
            ["system"] = DiagnosticStatus.Pass,
            ["sensor"] = DiagnosticStatus.Unverified,
        };

        Assert.Equal(
            DiagnosticStatus.Unverified,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
        checks["sensor"] = DiagnosticStatus.Pass;
        Assert.Equal(
            DiagnosticStatus.Pass,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
        checks["sensor"] = DiagnosticStatus.Fail;
        Assert.Equal(
            DiagnosticStatus.Fail,
            DiagnosticReporting.Conclusion(checks, ["system", "sensor"]));
    }

    [Fact]
    public async Task SettingsRoundTripPreservesWireValuesAndNeverHardwareMode()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "settings.json");
        var store = new SettingsStore(path);
        await store.SaveAsync(new ProductSettings
        {
            UiLanguage = UiLanguage.ZhCn,
            SmuBackend = SmuBackendKind.Legacy,
            CoreRanking = [1, 0],
            RankingEnvironmentId = new string('a', 64),
            HardwareModeEnabled = true,
        }, CancellationToken.None);

        var json = await File.ReadAllTextAsync(path);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Contains("\"ui_language\": \"zh_CN\"", json, StringComparison.Ordinal);
        Assert.Contains("\"smu_backend\": \"legacy\"", json, StringComparison.Ordinal);
        Assert.Contains("\"sample_interval_ms\": 150", json, StringComparison.Ordinal);
        Assert.Contains("\"ranking_environment_id\"", json, StringComparison.Ordinal);
        Assert.False(loaded.HardwareModeEnabled);
        Assert.Equal([1, 0], loaded.CoreRanking);
        Assert.Equal(new string('a', 64), loaded.RankingEnvironmentId);
    }

    [Theory]
    [InlineData("""{"core_ranking":null}""")]
    [InlineData("""{"ranking_environment_id":null}""")]
    [InlineData("""{"selected_sensor_id":null}""")]
    public async Task SettingsStoreRejectsNullValuesAsInvalidData(string json)
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var path = Path.Combine(_temporaryDirectory, "settings.json");
        await File.WriteAllTextAsync(path, json);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new SettingsStore(path).LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ReportWriterKeepsSchemaVersionOneAndSnakeCaseContract()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var session = SampleSession();
        var paths = await ReportWriter.WriteBundleAsync(
            session,
            _temporaryDirectory,
            new Dictionary<string, object?> { ["minimum_offset"] = -30 },
            CancellationToken.None);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(paths.Json));
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schema_version").GetInt32());
        Assert.Equal("0.5.3", root.GetProperty("application").GetProperty("version").GetString());
        Assert.True(
            root.GetProperty("session").GetProperty("restored_all_cores_to_zero").GetBoolean());
        Assert.True(File.Exists(paths.ResultsCsv));
        Assert.True(File.Exists(paths.CandidatesCsv));
        Assert.True(File.Exists(paths.SamplesCsv));
        Assert.True(File.Exists(paths.VoltageProfilesCsv));
        Assert.StartsWith(
            "core_id,rank,candidate_offset,",
            await File.ReadAllTextAsync(paths.SamplesCsv),
            StringComparison.Ordinal);
        Assert.StartsWith(
            "target_voltage_v,is_default_profile,completed_at,",
            await File.ReadAllTextAsync(paths.VoltageProfilesCsv),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task SessionLoggerSerializesConcurrentEntriesBeforeDispose()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        var logger = new SessionLogger(_temporaryDirectory);
        await Task.WhenAll(Enumerable.Range(0, 100).Select(index =>
            logger.WriteAsync(
                "info",
                "event",
                new Dictionary<string, object?> { ["index"] = index })));
        await logger.DisposeAsync();

        Assert.Equal(100, File.ReadLines(logger.TextPath).Count());
        Assert.Equal(100, File.ReadLines(logger.JsonLinesPath).Count());
    }

    [Fact]
    public async Task RecoveryRetriesOneWriteFailure()
    {
        var topology = CoreTopology.Create(new Dictionary<int, IEnumerable<int>>
        {
            [0] = [0, 2],
            [1] = [1, 3],
        });
        var backend = new MockCurveOptimizerBackend(topology)
        {
            FailOnWriteNumber = 1,
        };
        var result = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        Assert.True(result.Success);
        Assert.Equal(2, result.Attempts);
    }

    [Fact]
    public async Task RecoveryReportsPersistentWriteFailure()
    {
        var backend = new AlwaysFailBackend();
        var result = await HardwareRecovery.RestoreAllCoresToZeroAsync(backend);
        Assert.False(result.Success);
        Assert.Equal(2, result.Attempts);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temporaryDirectory))
            Directory.Delete(_temporaryDirectory, recursive: true);
        GC.SuppressFinalize(this);
    }

    private static VoltageSample DiagnosticSample(
        long sequence,
        long milliseconds,
        double voltage) =>
        new(
            milliseconds * 1_000_000,
            DateTimeOffset.UnixEpoch.AddMilliseconds(milliseconds),
            voltage,
            "/cpu/0",
            "sensor_helper")
        {
            Sequence = sequence,
            UpdateSequence = sequence,
            ValueChanged = true,
        };

    private static byte[] ProcessorCoreRecord(ulong mask, ushort group)
    {
        var affinitySize = IntPtr.Size + 8;
        var bytes = new byte[32 + affinitySize];
        BitConverter.GetBytes(0u).CopyTo(bytes, 0);
        BitConverter.GetBytes((uint)bytes.Length).CopyTo(bytes, 4);
        bytes[8] = 1;
        BitConverter.GetBytes((ushort)1).CopyTo(bytes, 30);
        if (IntPtr.Size == 8)
            BitConverter.GetBytes(mask).CopyTo(bytes, 32);
        else
            BitConverter.GetBytes(checked((uint)mask)).CopyTo(bytes, 32);
        BitConverter.GetBytes(group).CopyTo(bytes, 32 + IntPtr.Size);
        return bytes;
    }

    private static MemoryStream CreateComponentBundle(
        params (string Path, string Content)[] files)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in files)
            {
                var entry = archive.CreateEntry(file.Path);
                using var writer = new StreamWriter(
                    entry.Open(),
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(file.Content);
            }

            var manifest = new
            {
                schema_version = 1,
                runtime_version = "8.0.29",
                runtime_root = "runtime",
                files = files.Select(file =>
                {
                    var bytes = Encoding.UTF8.GetBytes(file.Content);
                    return new
                    {
                        path = file.Path,
                        length = bytes.LongLength,
                        sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                    };
                }).ToArray(),
            };
            var manifestEntry = archive.CreateEntry("components.manifest.json");
            using var manifestWriter = new StreamWriter(
                manifestEntry.Open(),
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            manifestWriter.Write(JsonSerializer.Serialize(manifest));
        }
        stream.Position = 0;
        return stream;
    }

    private static AlignmentSessionResult SampleSession()
    {
        var statistics = new VoltageStatistics(2, 1.2, 1.2, 1.2, 1.2, 1.2, 0, 150, 150);
        var sample = new VoltageSample(
            1,
            DateTimeOffset.UnixEpoch,
            1.2,
            "sensor",
            "mock");
        var measurement = new CandidateMeasurement(
            0,
            0,
            1.2,
            1.2,
            0,
            statistics,
            DateTimeOffset.UnixEpoch,
            [sample, sample with { MonotonicNanoseconds = 2 }]);
        var result = new CoreAlignmentResult(
            0,
            [0, 1],
            1,
            true,
            false,
            0,
            1.2,
            1.2,
            0,
            true,
            MatchStatus.Matched,
            [measurement]);
        return new AlignmentSessionResult(
            Guid.NewGuid().ToString(),
            new CpuInfo("AuthenticAMD", "Mock", 1, 2, true),
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch.AddMinutes(1),
            0,
            1.2,
            [result],
            "completed",
            "sensor",
            [0],
            true,
            5225,
            5250,
            true
            ,
            []);
    }

    private static HardwareInfoSnapshot SampleHardwareInfo() =>
        new()
        {
            SchemaVersion = HardwareInfoSnapshot.CurrentSchemaVersion,
            CapturedAtUtc = new DateTimeOffset(2026, 7, 29, 3, 0, 0, TimeSpan.Zero),
            Source = new HardwareInfoSource
            {
                Backend = HardwareInfoSnapshot.CurrentBackend,
                Version = HardwareInfoSnapshot.CurrentBackendVersion,
                Command = HardwareInfoSnapshot.CurrentCommand,
            },
            Hardware = new HardwareInfoDetails
            {
                Cpu = "AMD Ryzen 7 9800X3D 8-Core Processor",
                Cpuid = "B40F40 (GraniteRidge)",
                Model = "44",
                Package = "FPX",
                Configuration = "1 CCD / 1 CCX / 8 physical cores",
                MotherboardVendor = "Micro-Star International Co., Ltd.",
                MotherboardModel = "MPG X870I EDGE TI EVO WIFI (MS-7E50)",
                Bios = "1.A32",
                Firmware = "0B404035",
                Smu = "98.83.0",
            },
        };

    private static IReadOnlyDictionary<int, bool> ParseArcaCoreStatuses(string output) =>
        SmuOutputParser.ParseCoreStatuses(output, legacy: false);

    private static SmuCoreLayout ParseArcaCoreLayout(string output) =>
        SmuOutputParser.ParseCoreLayout(output, legacy: false);

    private static SmuTopologyValidation ValidateArcaTopology(
        CoreTopology topology,
        int offsetCount,
        SmuCoreLayout enabled,
        SmuCoreLayout physical) =>
        RyzenSmuCliBackend.ValidateTopology(
            topology,
            offsetCount,
            enabled,
            physical,
            legacyOutput: false);

    private sealed class AlwaysFailBackend : ICurveOptimizerBackend
    {
        private static readonly CoreTopology Topology =
            CoreTopology.Create(new Dictionary<int, IEnumerable<int>> { [0] = [0] });

        public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, int>>(new Dictionary<int, int> { [0] = -1 });

        public Task SetOffsetsAsync(
            IReadOnlyDictionary<int, int> offsets,
            CancellationToken cancellationToken) =>
            Task.FromException(new BackendException("persistent failure"));

        public Task VerifyOffsetsAsync(
            IReadOnlyDictionary<int, int> expected,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<CoreTopology> GetEnabledCoreMappingAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Topology);
    }

    private sealed class CountingHardwareInfoProvider : IHardwareInfoProvider
    {
        private readonly HardwareInfoSnapshot? _snapshot;
        private readonly Exception? _exception;

        public CountingHardwareInfoProvider(HardwareInfoSnapshot snapshot) =>
            _snapshot = snapshot;

        public CountingHardwareInfoProvider(Exception exception) =>
            _exception = exception;

        public int CaptureCount { get; private set; }

        public Task<HardwareInfoSnapshot> CaptureAsync(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CaptureCount++;
            return _exception is null
                ? Task.FromResult(_snapshot!)
                : Task.FromException<HardwareInfoSnapshot>(_exception);
        }
    }
}
