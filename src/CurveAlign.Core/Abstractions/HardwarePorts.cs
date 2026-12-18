// SPDX-License-Identifier: GPL-3.0-only
using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Abstractions;

public interface ICurveOptimizerBackend
{
    Task<IReadOnlyDictionary<int, int>> GetOffsetsAsync(CancellationToken cancellationToken);
    Task SetOffsetsAsync(
        IReadOnlyDictionary<int, int> offsets,
        CancellationToken cancellationToken);
    Task VerifyOffsetsAsync(
        IReadOnlyDictionary<int, int> expected,
        CancellationToken cancellationToken);
    Task<CoreTopology> GetEnabledCoreMappingAsync(CancellationToken cancellationToken);
}

public interface IFrequencyLimitBackend
{
    Task<int> GetFmaxAsync(CancellationToken cancellationToken);
    Task SetFmaxAsync(int megahertz, CancellationToken cancellationToken);
}

public sealed record HardwareControlState(
    IReadOnlyDictionary<int, int> Offsets,
    int FmaxMhz);

/// <summary>
/// Optional acceleration port for hardware adapters that can update and
/// read Curve Optimizer and FMax state in one helper-process invocation.
/// Callers must still validate the returned live state against their request.
/// </summary>
public interface ICombinedHardwareStateBackend
{
    Task<HardwareControlState> ReadHardwareStateAsync(
        CancellationToken cancellationToken);

    Task<HardwareControlState> ApplyAndReadHardwareStateAsync(
        IReadOnlyDictionary<int, int>? offsets,
        int? fmaxMhz,
        CancellationToken cancellationToken);
}

public interface IVoltageProvider : IAsyncDisposable
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<VoltageSensor>> EnumerateVoltageSensorsAsync(
        CancellationToken cancellationToken);
    Task SelectSensorAsync(string sensorId, CancellationToken cancellationToken);
    Task<VoltageSample> ReadVoltageAsync(CancellationToken cancellationToken);
    Task<long> PrepareMeasurementWindowAsync(CancellationToken cancellationToken);
}

public interface ICoreRankingProvider
{
    Task<IReadOnlyList<RankedCore>> GetRankedPhysicalCoresAsync(
        CancellationToken cancellationToken);
}

public interface IWorkloadController : IAsyncDisposable
{
    bool IsRunning { get; }
    Task StartAsync(int logicalCpuId, CancellationToken cancellationToken);
    Task StopAsync(CancellationToken cancellationToken);
}
