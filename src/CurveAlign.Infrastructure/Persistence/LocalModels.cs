// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Infrastructure.Persistence;

public sealed record StandardFmaxResolution(bool Matched, int? FmaxMhz, int? CcdCount, int? NominalCoreCount);

public static class CurveGrid
{
    public const string ZeroOffsetPhase = "zero_offset";
    public const string AlignedPhase = "aligned";
    public const string AlignedMinus8Phase = "aligned_minus_8";
    public const int AlignedMinus8Floor = -43;
    public const int CurveRadiusMhz = 200;
    public const int CurveStepMhz = 25;
    public const int CurvePointCount = 17;
}

public sealed record TuningCheckupProfile(
    string CpuModel,
    string EnvironmentId,
    string TopologyHash,
    int StandardFmaxMhz,
    int? MaximumOperatingTemperatureCelsius,
    string TemperatureReferenceRevision,
    string PayloadSha256);

public sealed record DeviceTuningCurvePoint(
    int FmaxMhz,
    int RepresentativeMicrovolts);

public sealed record DeviceTuningCurveCoreOffset(
    int CoreIndex,
    int Offset);

public sealed record DeviceTuningCurveSeries(
    string Phase,
    int RequestedOffsetDelta,
    IReadOnlyList<DeviceTuningCurveCoreOffset> Offsets,
    IReadOnlyList<DeviceTuningCurvePoint> Points);

public sealed record DeviceTuningCurveSet(
    DeviceTuningCurveSeries ZeroOffset,
    DeviceTuningCurveSeries Aligned,
    DeviceTuningCurveSeries AlignedMinus8);

public sealed record DeviceTuningCurveResolution(
    string CpuModel,
    string EnvironmentId,
    string TopologyHash,
    int PhysicalCoreCount,
    int CcdCount,
    int StandardFmaxMhz,
    int FmaxStartMhz,
    int FmaxEndMhz,
    int FmaxStepMhz,
    int PointsPerCurve,
    DeviceTuningCurveSet? CurveSet, DateTimeOffset? CompletedAt = null);

public sealed record SiliconQualityCurvePoint(
    int FmaxMhz,
    int RepresentativeMicrovolts);

public sealed record SiliconQualityCurveSeries(
    IReadOnlyList<SiliconQualityCurvePoint> Points);

public sealed record SiliconQualityCurveResolution(
    string CpuModel,
    int StandardFmaxMhz,
    int FmaxStartMhz,
    int FmaxEndMhz,
    int FmaxStepMhz,
    int PointsPerCurve,
    SiliconQualityCurveSeries? Best,
    SiliconQualityCurveSeries? Worst,
    SiliconQualityCurveSeries? Current,
    SiliconQualityCurveSeries? Reference = null,
    int SampleCount = 0,
    DateTimeOffset? LatestAt = null,
    IReadOnlyList<int>? CcdLayout = null);
