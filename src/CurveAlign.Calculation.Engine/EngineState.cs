// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json.Serialization;

namespace CurveAlign.Calculation.Engine;

[JsonConverter(typeof(JsonStringEnumConverter<EngineStage>))]
internal enum EngineStage
{
    ZeroOffsetBaseline,
    RankingBaseline,
    AlignmentSearch,
    CurveSweep,
    VoltageLimitAlignedStart,
    VoltageLimitSearch,
    AwaitingVoltageLimitDecision,
    Completed,
    Aborted,
}

internal sealed class EngineState
{
    public required CalculationStartRequest Request { get; set; }
    public required List<CalculationCore> Ranking { get; set; }
    public required Dictionary<int, int> InitialOffsets { get; set; }
    public required int EffectiveFmaxMhz { get; set; }
    public required int RestoreFmaxMhz { get; set; }
    public bool FmaxVerified { get; set; }
    public EngineStage Stage { get; set; }
    public long Sequence { get; set; }
    public long Revision { get; set; }
    public PendingMeasureState? PendingMeasure { get; set; }
    public bool PendingUserDecision { get; set; }
    public int CcdIndex { get; set; }
    public int CoreIndex { get; set; }
    public int StableWindowIndex { get; set; }
    public List<RawVoltageSample> StableSamples { get; set; } = [];
    public Dictionary<int, MeasurementState> ZeroBaselines { get; set; } = [];
    public Dictionary<int, MeasurementState> RankingBaselines { get; set; } = [];
    public Dictionary<int, CcdState> CcdResults { get; set; } = [];
    public Dictionary<int, CoreResultState> AlignmentResults { get; set; } = [];
    public AlignmentSearchState? AlignmentSearch { get; set; }
    public int InheritedAlignmentStart { get; set; }
    public ContributionState? Contribution { get; set; }
    public VoltageLimitState? VoltageLimit { get; set; }
    public List<ConfigurationState> Configurations { get; set; } = [];
    public List<ContributionCheckpointState> ContributionCheckpoints { get; set; } = [];
    public List<ArchivedVoltageProfileState> VoltageProfiles { get; set; } = [];
}

internal sealed class PendingMeasureState
{
    public required string Token { get; set; }
    public required Dictionary<int, int> Offsets { get; set; }
    public int? FmaxMhz { get; set; }
    public int PhysicalCoreId { get; set; }
    public int LogicalProcessorId { get; set; }
}

internal sealed class MeasurementState
{
    public int PhysicalCoreId { get; set; }
    public int CcdId { get; set; }
    public int Offset { get; set; }
    public double RepresentativeMicrovolts { get; set; }
    public double ReferenceMicrovolts { get; set; }
    public required VoltageWindowStatistics Statistics { get; set; }
    public required List<RawVoltageSample> Samples { get; set; }
}

internal sealed class CcdState
{
    public int CcdId { get; set; }
    public int ReferenceCoreId { get; set; }
    public double ReferenceMicrovolts { get; set; }
    public required List<int> Ranking { get; set; }
}

internal sealed class CoreResultState
{
    public int PhysicalCoreId { get; set; }
    public int CcdId { get; set; }
    public int Rank { get; set; }
    public bool IsGoldCore { get; set; }
    public bool IsSilverCore { get; set; }
    public int Offset { get; set; }
    public double MeasuredMicrovolts { get; set; }
    public double ReferenceMicrovolts { get; set; }
    public required string Status { get; set; }
    public List<MeasurementState> Measurements { get; set; } = [];
}

internal sealed class AlignmentSearchState
{
    public int PhysicalCoreId { get; set; }
    public double ReferenceMicrovolts { get; set; }
    public int StartOffset { get; set; }
    public bool InheritedStartActive { get; set; }
    public required List<int> CandidateOffsets { get; set; }
    public int CandidateIndex { get; set; }
    public List<MeasurementState> Measurements { get; set; } = [];
}

internal sealed class ContributionState
{
    public required List<int> FmaxValuesMhz { get; set; }
    public int FmaxIndex { get; set; }
    public int? ActualFmaxMhz { get; set; }
    public int PhaseIndex { get; set; }
    public int TargetCcdIndex { get; set; }
    public List<MeasurementState> PhaseMeasurements { get; set; } = [];
}

internal sealed class VoltageLimitState
{
    public int AlignedStartCcdIndex { get; set; }
    public Dictionary<int, VoltageProfileState> PreviousProfiles { get; set; } = [];
    public Dictionary<int, long> TargetsMicrovolts { get; set; } = [];
    public Dictionary<int, double> StartingVoltages { get; set; } = [];
    public int RoundNumber { get; set; }
    public int SearchCcdIndex { get; set; }
    public int SearchCoreIndex { get; set; }
    public int? InheritedStart { get; set; }
    public VoltageProfileSearchState? Search { get; set; }
    public Dictionary<int, VoltageProfileState> CurrentRoundProfiles { get; set; } = [];
}

internal sealed class VoltageProfileState
{
    public int CcdId { get; set; }
    public long TargetMicrovolts { get; set; }
    public bool IsDefaultProfile { get; set; }
    public required List<VoltageProfileCoreState> Results { get; set; }
}

internal sealed class ArchivedVoltageProfileState
{
    public int Round { get; set; }
    public bool IsAlignedStartingProfile { get; set; }
    public required VoltageProfileState Profile { get; set; }
}

internal sealed class VoltageProfileCoreState
{
    public int PhysicalCoreId { get; set; }
    public int Offset { get; set; }
    public double? MeasuredMicrovolts { get; set; }
    public double TargetMicrovolts { get; set; }
    public required string Status { get; set; }
    public List<MeasurementState> Measurements { get; set; } = [];
}

internal sealed class VoltageProfileSearchState
{
    public int PhysicalCoreId { get; set; }
    public int CcdId { get; set; }
    public long TargetMicrovolts { get; set; }
    public int StartOffset { get; set; }
    public int FallbackOffset { get; set; }
    public bool InheritedShortcut { get; set; }
    public int PreviousOffset { get; set; }
    public double? PriorVoltage { get; set; }
    public int SelectedOffset { get; set; }
    public double? SelectedVoltage { get; set; }
    public string SelectedStatus { get; set; } = "nearest_match";
    public required List<int> CandidateOffsets { get; set; }
    public int CandidateIndex { get; set; }
    public List<MeasurementState> Measurements { get; set; } = [];
}

internal sealed class ConfigurationState
{
    public required string ConfigurationId { get; set; }
    public required string Source { get; set; }
    public required Dictionary<int, int> Offsets { get; set; }
    public int FmaxMhz { get; set; }
    public Dictionary<int, long> TargetMicrovoltsByCcd { get; set; } = [];
}

internal sealed class ContributionCheckpointState
{
    public int FmaxMhz { get; set; }
    public required string Phase { get; set; }
    public int RequestedOffsetDelta { get; set; }
    public required Dictionary<int, int> Offsets { get; set; }
    public required List<MeasurementState> Measurements { get; set; }
}
