// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Domain;

public readonly record struct ProcessorCoordinate(ushort Group, byte Processor);

public sealed record SystemTelemetryTargetSample(
    ushort Group,
    byte Processor,
    ulong AperfDelta,
    ulong MperfDelta,
    int MeasurementIntervalMilliseconds,
    double EffectiveMhz);

public sealed record SystemTelemetrySample(
    long Sequence,
    long ElapsedMilliseconds,
    DateTimeOffset WallTimeUtc,
    int MeasurementIntervalMilliseconds,
    int AcquisitionDurationMilliseconds,
    double VcoreVolts,
    double CpuTemperatureCelsius,
    string TemperatureSource,
    double PackagePowerWatts,
    string PackagePowerSource,
    IReadOnlyList<SystemTelemetryTargetSample> Targets);

public sealed record PhysicalCoreTelemetry(
    IReadOnlyDictionary<int, double> EffectiveFrequencyByCoreMhz,
    double AverageEffectiveFrequencyMhz,
    double MinimumEffectiveFrequencyMhz,
    double MaximumEffectiveFrequencyMhz);

public enum TuningCheckupPhase
{
    Idle,
    BaselineObservation,
    BoostProbe,
    HeavyWarmup,
    SteadyLoad,
    Completed,
    Canceled,
    Failed,
}

public sealed record TuningCheckupObservation(
    TuningCheckupPhase Phase,
    DateTimeOffset CapturedAtUtc,
    int ElapsedMilliseconds,
    int TemperatureMilliCelsius,
    int VcoreMicrovolts,
    int PackagePowerMilliwatts,
    int AverageEffectiveFrequencyMhz,
    int MinimumEffectiveFrequencyMhz,
    int MaximumEffectiveFrequencyMhz,
    bool AllWorkersHealthy);

public sealed record TuningCheckupTrendPoint(
    string Phase,
    int Sequence,
    int ElapsedSeconds,
    int SampleCount,
    int TemperatureMilliCelsius,
    int VcoreMicrovolts,
    int PackagePowerMilliwatts,
    int AverageEffectiveFrequencyMhz);

public sealed record TuningCheckupStageSummary(
    string Phase,
    int DurationSeconds,
    int SampleCount,
    int AverageTemperatureMilliCelsius,
    int PeakTemperatureMilliCelsius,
    int AverageVcoreMicrovolts,
    int AveragePackagePowerMilliwatts,
    int PeakPackagePowerMilliwatts,
    int AverageEffectiveFrequencyMhz,
    int MinimumEffectiveFrequencyMhz,
    int MaximumEffectiveFrequencyMhz);

public sealed record TuningCheckupCoreBoost(
    int CoreIndex,
    int AverageEffectiveFrequencyMhz,
    int PeakEffectiveFrequencyMhz,
    int AverageVcoreMicrovolts,
    bool BackgroundLoadUncertain);

public sealed record TuningCheckupStabilityResult(
    bool Satisfied,
    double SampleCoverage,
    double TemperatureSlopeCelsiusPerMinute,
    double TemperatureRangeCelsius,
    double PowerHalfDifferencePercent,
    double PowerCoefficientOfVariationPercent,
    double FrequencyHalfDifferencePercent,
    double FrequencyCoefficientOfVariationPercent,
    bool AllWorkersHealthy);

public enum TuningCheckupThermalEvidence
{
    InsufficientReference,
    HeadroomAvailable,
    LimitedHeadroom,
    NearLimit,
}

public enum TuningCheckupFrequencyEvidence
{
    Maintained,
    Variable,
    Declined,
}

public enum TuningCheckupCoAggressiveness
{
    NoReference,
    Default,
    MoreConservative,
    Aligned,
    AlignedToMinus8,
    MoreAggressive,
    CustomMixed,
}

public sealed record TuningCheckupEvidence(
    TuningCheckupThermalEvidence Thermal,
    bool ThermalPeakWarning,
    double? AverageThermalHeadroomCelsius,
    double? PeakThermalHeadroomCelsius,
    TuningCheckupFrequencyEvidence Frequency,
    double LightBoostVsFmaxMhz,
    double HeavyFrequencyChangePercent,
    TuningCheckupCoAggressiveness CoAggressiveness,
    bool CoolingSuggestionApplies);

public sealed record TuningCheckupCompatibilityIdentity(
    string CpuModel,
    string EnvironmentId,
    string TopologyHash,
    string ConfigurationHash,
    string ProtocolVersion);

public sealed record TuningCheckupLocalReport
{
    public required Guid ReportId { get; init; }
    public required TuningCheckupCompatibilityIdentity Identity { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required int PhysicalCoreCount { get; init; }
    public required int CcdCount { get; init; }
    public required int StandardFmaxMhz { get; init; }
    public int? MaximumOperatingTemperatureCelsius { get; init; }
    public required string TemperatureReferenceRevision { get; init; }
    public required string ProfilePayloadSha256 { get; init; }
    public required int FmaxMhz { get; init; }
    public required IReadOnlyDictionary<int, int> Offsets { get; init; }
    public required string ArcaVersion { get; init; }
    public required string TelemetrySchemaVersion { get; init; }
    public required string WorkloadProfile { get; init; }
    public required int WorkloadRevision { get; init; }
    public required int WorkerCount { get; init; }
    public required int MinimumActiveWorkers { get; init; }
    public required int WorkloadHeartbeatCount { get; init; }
    public required int TelemetrySampleIntervalMilliseconds { get; init; }
    public required int ExpectedTelemetrySampleCount { get; init; }
    public required int ValidTelemetrySampleCount { get; init; }
    public required bool AllWorkloadWorkersHealthy { get; init; }
    public required bool Completed { get; init; }
    public required bool ProtocolValid { get; init; }
    public required bool ConfigurationUnchanged { get; init; }
    public bool? LiveSteadyStateReached { get; init; }
    public bool BaselineEligible { get; init; }
    public string ReviewResult { get; init; } = "";
    public required bool SteadyStateReached { get; init; }
    public required IReadOnlyList<TuningCheckupStageSummary> Stages { get; init; }
    public required IReadOnlyList<TuningCheckupCoreBoost> CoreBoost { get; init; }
    public required IReadOnlyList<TuningCheckupTrendPoint> Trend5Seconds { get; init; }
    public required TuningCheckupEvidence Evidence { get; init; }
}
