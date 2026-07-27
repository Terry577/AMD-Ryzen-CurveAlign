using System.Text.Json;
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
    public void ParsesMappedPhysicalCoreStatuses()
    {
        const string output = """
            Physical core 0: Enabled (enabled core 0)
            Physical core 1: Disabled
            Physical core 2: Enabled (enabled core 1)
            """;
        var statuses = SmuOutputParser.ParseCoreStatuses(output, legacy: false);
        Assert.True(statuses[0]);
        Assert.False(statuses[1]);
        Assert.True(statuses[2]);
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
            """{"kind":"sensor","sensor_id":"/cpu/0","hardware_name":"CPU","sensor_name":"Vcore","sensor_type":"Voltage","value":1.2,"update_sequence":1}""");
        var sample = SensorProtocol.ParseVoltage(
            """{"kind":"voltage","timestamp_ns":123,"wall_time_utc":"2026-01-01T00:00:00Z","sequence":1,"update_sequence":1,"voltage_v":1.225,"value_changed":true}""",
            sensor.SensorId);
        Assert.Equal("/cpu/0", sensor.SensorId);
        Assert.Equal(1.225, sample.VoltageV, 6);
        Assert.Equal(TimeSpan.Zero, sample.WallTimeUtc.Offset);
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
            HardwareModeEnabled = true,
        }, CancellationToken.None);

        var json = await File.ReadAllTextAsync(path);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.Contains("\"ui_language\": \"zh_CN\"", json, StringComparison.Ordinal);
        Assert.Contains("\"smu_backend\": \"legacy\"", json, StringComparison.Ordinal);
        Assert.Contains("\"sample_interval_ms\": 150", json, StringComparison.Ordinal);
        Assert.False(loaded.HardwareModeEnabled);
        Assert.Equal([1, 0], loaded.CoreRanking);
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
        Assert.Equal("0.4.1", root.GetProperty("application").GetProperty("version").GetString());
        Assert.True(
            root.GetProperty("session").GetProperty("restored_all_cores_to_zero").GetBoolean());
        Assert.True(File.Exists(paths.ResultsCsv));
        Assert.True(File.Exists(paths.CandidatesCsv));
        Assert.True(File.Exists(paths.SamplesCsv));
        Assert.True(File.Exists(paths.VoltageProfilesCsv));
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
            true,
            []);
    }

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
}
