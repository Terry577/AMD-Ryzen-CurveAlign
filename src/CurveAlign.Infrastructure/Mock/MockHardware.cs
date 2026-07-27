using CurveAlign.Core.Abstractions;
using CurveAlign.Core.Algorithm;
using CurveAlign.Core.Domain;

namespace CurveAlign.Infrastructure.Mock;

public sealed class MockCurveOptimizerBackend :
    ICurveOptimizerBackend,
    IFrequencyLimitBackend
{
    private readonly CoreTopology _topology;
    private readonly Dictionary<int, int> _offsets;
    private int _writeCount;
    private int _fmaxWriteCount;
    private int _fmaxMhz;

    public MockCurveOptimizerBackend(CoreTopology topology, int initialFmaxMhz = 5225)
    {
        _topology = topology;
        _offsets = topology.PhysicalCoreIds.ToDictionary(id => id, _ => 0);
        _fmaxMhz = Limits.ValidateFmax(initialFmaxMhz);
    }

    public List<IReadOnlyDictionary<int, int>> WriteHistory { get; } = [];
    public List<int> FmaxWriteHistory { get; } = [];
    public int? FailOnWriteNumber { get; set; }
    public int? FailOnFmaxWriteNumber { get; set; }

    public Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyDictionary<int, int>>(
            new Dictionary<int, int>(_offsets));
    }

    public Task SetOffsetsAsync(
        IReadOnlyDictionary<int, int> offsets,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Limits.ValidateOffsets(offsets);
        if (!offsets.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
            throw new BackendException("Mock writes require a complete physical-core layout.");
        _writeCount++;
        if (FailOnWriteNumber == _writeCount)
            throw new BackendException("Injected mock write failure.");
        foreach (var pair in offsets)
            _offsets[pair.Key] = pair.Value;
        WriteHistory.Add(new Dictionary<int, int>(_offsets));
        return Task.CompletedTask;
    }

    public Task VerifyOffsetsAsync(
        IReadOnlyDictionary<int, int> expected,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Limits.ValidateOffsets(expected);
        if (!expected.Keys.Order().SequenceEqual(_topology.PhysicalCoreIds))
            throw new BackendException("Mock verification requires a complete physical-core layout.");
        var mismatches = expected.Where(pair =>
            !_offsets.TryGetValue(pair.Key, out var actual) || actual != pair.Value).ToArray();
        if (mismatches.Length != 0)
            throw new BackendException("Mock offset verification failed.");
        return Task.CompletedTask;
    }

    public Task<CoreTopology> GetEnabledCoreMappingAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_topology);
    }

    public Task<int> GetFmaxAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_fmaxMhz);
    }

    public Task SetFmaxAsync(int megahertz, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var validated = Limits.ValidateFmax(megahertz);
        _fmaxWriteCount++;
        if (FailOnFmaxWriteNumber == _fmaxWriteCount)
            throw new BackendException("Injected mock FMax write failure.");
        _fmaxMhz = validated;
        FmaxWriteHistory.Add(validated);
        return Task.CompletedTask;
    }
}

public sealed class MockWorkloadController : IWorkloadController
{
    private readonly Dictionary<int, int> _logicalToPhysical;

    public MockWorkloadController(CoreTopology topology)
    {
        _logicalToPhysical = topology.PhysicalToLogical
            .SelectMany(pair => pair.Value.Select(logical => (logical, physical: pair.Key)))
            .ToDictionary(pair => pair.logical, pair => pair.physical);
    }

    public bool IsRunning { get; private set; }
    public int? CurrentPhysicalCoreId { get; private set; }
    public int? CurrentLogicalCpuId { get; private set; }

    public Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_logicalToPhysical.TryGetValue(logicalCpuId, out var physical))
            throw new ArgumentException($"Unknown logical CPU {logicalCpuId}.");
        CurrentLogicalCpuId = logicalCpuId;
        CurrentPhysicalCoreId = physical;
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        CurrentLogicalCpuId = null;
        CurrentPhysicalCoreId = null;
        IsRunning = false;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class ExternalWorkloadController : IWorkloadController
{
    public bool IsRunning { get; private set; }

    public Task StartAsync(int logicalCpuId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsRunning = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        IsRunning = false;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public sealed class ManualCoreRankingProvider : ICoreRankingProvider
{
    private readonly IReadOnlyList<RankedCore> _ranking;

    public ManualCoreRankingProvider(CoreTopology topology, IReadOnlyList<int> rankedCoreIds)
    {
        var expected = topology.PhysicalCoreIds.Order().ToArray();
        if (!rankedCoreIds.Order().SequenceEqual(expected))
            throw new ArgumentException("Ranking must contain every physical core exactly once.");
        _ranking = rankedCoreIds.Select((coreId, index) => new RankedCore(
            coreId,
            topology.LogicalIdsFor(coreId),
            index + 1,
            null,
            index == 0,
            index == 1,
            "manual")).ToArray();
    }

    public Task<IReadOnlyList<RankedCore>> GetRankedPhysicalCoresAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_ranking);
    }
}

public sealed class MockVoltageProvider : IVoltageProvider
{
    private readonly MockCurveOptimizerBackend _backend;
    private readonly MockWorkloadController _workload;
    private readonly IReadOnlyDictionary<int, int> _targetOffsets;
    private readonly double _referenceVoltage;
    private readonly double _voltsPerStep;
    private readonly long _intervalNanoseconds;
    private readonly double[] _noise = [0, 0.0002, -0.0002, 0.0001, -0.0001];
    private bool _initialized;
    private bool _selected;
    private int _sampleIndex;
    private long _monotonicNanoseconds = 1_000_000_000;
    private DateTimeOffset _wallTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public MockVoltageProvider(
        MockCurveOptimizerBackend backend,
        MockWorkloadController workload,
        IReadOnlyDictionary<int, int> targetOffsets,
        double referenceVoltage = 1.225,
        double voltsPerStep = 0.004,
        TimeSpan? interval = null)
    {
        _backend = backend;
        _workload = workload;
        _targetOffsets = targetOffsets;
        _referenceVoltage = referenceVoltage;
        _voltsPerStep = voltsPerStep;
        var sampleInterval = interval ?? TimeSpan.FromMilliseconds(150);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(
            sampleInterval,
            TimeSpan.Zero,
            nameof(interval));
        _intervalNanoseconds = (long)(sampleInterval.TotalSeconds *
                                      1_000_000_000);
    }

    public int? FailAfterSamples { get; set; }

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _initialized = true;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IReadOnlyList<VoltageSensor>>([
            new(
                "mock/core-voltage",
                "Mock AMD CPU",
                "Mock Core Voltage",
                "Voltage",
                _referenceVoltage,
                "mock"),
        ]);
    }

    public Task SelectSensorAsync(string sensorId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(sensorId, "mock/core-voltage", StringComparison.Ordinal))
            throw new SensorException($"Unknown mock sensor {sensorId}.");
        _selected = true;
        return Task.CompletedTask;
    }

    public async Task<VoltageSample> ReadVoltageAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_initialized || !_selected)
            throw new SensorException("Mock voltage provider is not ready.");
        if (!_workload.IsRunning || _workload.CurrentPhysicalCoreId is null)
            throw new SensorException("Mock workload is not running.");
        if (FailAfterSamples is not null && _sampleIndex >= FailAfterSamples)
            throw new SensorException("Injected mock sensor failure.");
        var coreId = _workload.CurrentPhysicalCoreId.Value;
        var offsets = await _backend.GetOffsetsAsync(cancellationToken);
        var voltage = _referenceVoltage +
                      _voltsPerStep * (offsets[coreId] - _targetOffsets[coreId]) +
                      _noise[_sampleIndex % _noise.Length];
        _sampleIndex++;
        _monotonicNanoseconds += _intervalNanoseconds;
        _wallTime += TimeSpan.FromTicks(_intervalNanoseconds / 100);
        return new VoltageSample(
            _monotonicNanoseconds,
            _wallTime,
            voltage,
            "mock/core-voltage",
            "mock");
    }

    public Task<long> PrepareMeasurementWindowAsync(CancellationToken cancellationToken) =>
        Task.FromResult(0L);

    public ValueTask DisposeAsync()
    {
        _initialized = false;
        _selected = false;
        return ValueTask.CompletedTask;
    }
}
