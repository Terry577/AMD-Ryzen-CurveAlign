// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Domain;

public enum HeavyWorkloadPhase
{
    Starting,
    WarmingUp,
    Steady,
    Stopped,
}

public sealed record HeavyWorkloadTelemetrySample(
    long Sequence,
    long ElapsedMilliseconds,
    DateTimeOffset WallTimeUtc,
    double VcoreVolts,
    double CpuTemperatureCelsius,
    string Source);

public sealed record HeavyWorkloadProgress(
    HeavyWorkloadPhase Phase,
    int WorkerCount,
    int ActiveWorkerCount,
    long Iterations,
    long ElapsedMilliseconds,
    long WarmupElapsedMilliseconds,
    long SteadyElapsedMilliseconds);
