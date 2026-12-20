// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json.Serialization;

namespace CurveAlign.Calculation.Engine;

public static class CalculationAlgorithm
{
    public const string Version = "1.0";
}

public static class CalculationCancellationReasons
{
    public const string UserCancelled = "user_cancelled";
    public const string ApplicationClosed = "application_closed";
    public const string ExecutorFailure = "executor_failure";

    internal static IReadOnlySet<string> Allowed { get; } = new HashSet<string>(
    [
        UserCancelled,
        ApplicationClosed,
        ExecutorFailure,
    ], StringComparer.Ordinal);
}

[JsonConverter(typeof(JsonStringEnumConverter<CalculationMode>))]
public enum CalculationMode
{
    Alignment,
    VoltageLimit,
}

public sealed record CalculationCore(
    int PhysicalCoreId,
    int CcdId,
    IReadOnlyList<int> LogicalProcessorIds,
    int Rank,
    bool IsGoldCore,
    bool IsSilverCore,
    string RankingSource = "hardware");

public sealed record CalculationCpu(
    string Model,
    int CcdCount,
    int PhysicalCoreCount,
    int LogicalProcessorCount,
    IReadOnlyList<CalculationCore> Cores);

public sealed record CalculationHardwareState(
    IReadOnlyDictionary<int, int> Offsets,
    int FmaxMhz);

public sealed record CalculationSettings(
    int MinimumOffset,
    int VoltageToleranceMicrovolts,
    int SettleMilliseconds,
    int SampleIntervalMilliseconds,
    int SampleWindowMilliseconds,
    int MinimumValidSamples,
    int MaximumStandardDeviationMicrovolts,
    bool UseMeasuredRanking,
    bool UseLightWorkload);

public sealed record CalculationStartRequest(
    string SessionId,
    CalculationMode Mode,
    CalculationCpu Cpu,
    CalculationHardwareState InitialHardware,
    CalculationSettings Settings,
    bool MeasureCurveSweep = false,
    bool RestoreInitialFmaxOnSuccess = false);

public sealed record CalculationState(
    string AlgorithmVersion,
    long Revision,
    string Payload);

public sealed record CalculationTransition(
    CalculationState State,
    EngineDecision Decision);

public sealed record DecisionProgress(
    string StageCode,
    double ProgressPercent,
    int? CcdIndex = null,
    int? PhysicalCoreId = null,
    int? CurrentOffset = null,
    long? ReferenceMicrovolts = null,
    string? ResultStatus = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(MeasureVoltageWindowDecision), "measure_voltage_window")]
[JsonDerivedType(typeof(AwaitUserDecisionDecision), "await_user_decision")]
[JsonDerivedType(typeof(CompleteDecision), "complete")]
[JsonDerivedType(typeof(AbortDecision), "abort")]
public abstract record EngineDecision(
    string Token,
    long Sequence,
    DecisionProgress Progress);

public sealed record MeasureVoltageWindowDecision(
    string Token,
    long Sequence,
    DecisionProgress Progress,
    IReadOnlyDictionary<int, int> Offsets,
    int? FmaxMhz,
    int PhysicalCoreId,
    int LogicalProcessorId,
    int SettleMilliseconds,
    int SampleIntervalMilliseconds,
    int SampleCount,
    bool UseLightWorkload)
    : EngineDecision(Token, Sequence, Progress);

public sealed record AwaitUserDecisionDecision(
    string Token,
    long Sequence,
    DecisionProgress Progress,
    string PromptCode,
    long CompletedTargetMicrovolts,
    long NextTargetMicrovolts)
    : EngineDecision(Token, Sequence, Progress);

public sealed record CompleteDecision(
    string Token,
    long Sequence,
    DecisionProgress Progress,
    CalculationResult Result,
    IReadOnlyDictionary<int, int> RestoreOffsets,
    int RestoreFmaxMhz)
    : EngineDecision(Token, Sequence, Progress);

public sealed record AbortDecision(
    string Token,
    long Sequence,
    DecisionProgress Progress,
    string ReasonCode,
    IReadOnlyDictionary<int, int> RestoreOffsets,
    int RestoreFmaxMhz)
    : EngineDecision(Token, Sequence, Progress);

public sealed record RawVoltageSample(
    long TimestampNanoseconds,
    int Microvolts);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VoltageWindowEvidence), "voltage_window")]
[JsonDerivedType(typeof(UserDecisionEvidence), "user_decision")]
public abstract record CalculationEvidence(string Token);

public sealed record VoltageWindowEvidence(
    string Token,
    IReadOnlyDictionary<int, int> ActualOffsets,
    int? ActualFmaxMhz,
    int PhysicalCoreId,
    int LogicalProcessorId,
    IReadOnlyList<RawVoltageSample> Samples)
    : CalculationEvidence(Token);

public sealed record UserDecisionEvidence(
    string Token,
    bool ContinueRequested)
    : CalculationEvidence(Token);

public sealed record VoltageWindowStatistics(
    int SampleCount,
    int MinimumMicrovolts,
    int MaximumMicrovolts,
    double MeanMicrovolts,
    double MedianMicrovolts,
    double TrimmedMeanMicrovolts,
    double StandardDeviationMicrovolts,
    double AverageIntervalMilliseconds,
    double MaximumIntervalMilliseconds);

public sealed record MeasurementResult(
    int PhysicalCoreId,
    int CcdId,
    int Offset,
    double RepresentativeMicrovolts,
    double ReferenceMicrovolts,
    double AbsoluteErrorMicrovolts,
    VoltageWindowStatistics Statistics,
    IReadOnlyList<RawVoltageSample> Samples);

public sealed record CoreCalculationResult(
    int PhysicalCoreId,
    int CcdId,
    int Rank,
    bool IsGoldCore,
    bool IsSilverCore,
    int Offset,
    double MeasuredMicrovolts,
    double ReferenceMicrovolts,
    string Status,
    IReadOnlyList<MeasurementResult> Measurements);

public sealed record CcdCalculationResult(
    int CcdId,
    int ReferenceCoreId,
    double ReferenceMicrovolts,
    IReadOnlyList<int> Ranking);

public sealed record CalculatedConfiguration(
    string ConfigurationId,
    string Source,
    IReadOnlyDictionary<int, int> Offsets,
    int FmaxMhz,
    IReadOnlyDictionary<int, long> TargetMicrovoltsByCcd);

public sealed record ContributionCheckpointResult(
    int FmaxMhz,
    string Phase,
    int RequestedOffsetDelta,
    IReadOnlyDictionary<int, int> Offsets,
    IReadOnlyList<MeasurementResult> Measurements);

public sealed record VoltageLimitCoreResult(
    int PhysicalCoreId,
    int Offset,
    double? MeasuredMicrovolts,
    double TargetMicrovolts,
    string Status,
    IReadOnlyList<MeasurementResult> Measurements);

public sealed record VoltageLimitProfileResult(
    int Round,
    int CcdId,
    long TargetMicrovolts,
    bool IsDefaultProfile,
    bool IsAlignedStartingProfile,
    IReadOnlyList<VoltageLimitCoreResult> Results);

public sealed record CalculationResult(
    string SessionId,
    string AlgorithmVersion,
    CalculationMode Mode,
    int EffectiveFmaxMhz,
    IReadOnlyList<CcdCalculationResult> CcdResults,
    IReadOnlyList<CoreCalculationResult> AlignmentResults,
    IReadOnlyList<CalculatedConfiguration> Configurations,
    IReadOnlyList<MeasurementResult> ZeroOffsetBaselines,
    IReadOnlyList<MeasurementResult> RankingBaselines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<ContributionCheckpointResult> ContributionCheckpoints,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<VoltageLimitProfileResult>? VoltageLimitProfiles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ResultCode = null);
