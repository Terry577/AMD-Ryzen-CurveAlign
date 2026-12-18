// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;

namespace CurveAlign.Core.Domain;

public sealed record CpuInfo(
    string Manufacturer,
    string Model,
    int PhysicalCoreCount,
    int LogicalProcessorCount,
    bool SmtEnabled);

public sealed record CoreTopology(IReadOnlyDictionary<int, IReadOnlyList<int>> PhysicalToLogical)
{
    public IReadOnlyList<int> PhysicalCoreIds =>
        PhysicalToLogical.Keys.Order().ToArray();

    public IReadOnlyList<int> LogicalIdsFor(int physicalCoreId) =>
        PhysicalToLogical[physicalCoreId];

    public static CoreTopology Create(IDictionary<int, IEnumerable<int>> mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        if (mapping.Count == 0)
            throw new ArgumentException("At least one physical core is required.", nameof(mapping));
        if (!mapping.Keys.Order().SequenceEqual(Enumerable.Range(0, mapping.Count)))
            throw new ArgumentException(
                "Physical core IDs must be contiguous from zero.",
                nameof(mapping));

        var normalized = new Dictionary<int, IReadOnlyList<int>>();
        var allLogicalIds = new HashSet<int>();
        foreach (var pair in mapping.OrderBy(pair => pair.Key))
        {
            if (pair.Value is null)
                throw new ArgumentException(
                    $"Physical core {pair.Key} has no logical processor mapping.",
                    nameof(mapping));
            var logicalIds = pair.Value.Order().ToArray();
            if (logicalIds.Length == 0 || logicalIds.Any(id => id < 0))
                throw new ArgumentException(
                    $"Physical core {pair.Key} has an invalid logical processor mapping.",
                    nameof(mapping));
            if (logicalIds.Distinct().Count() != logicalIds.Length ||
                logicalIds.Any(id => !allLogicalIds.Add(id)))
                throw new ArgumentException(
                    "Logical processor IDs must be unique across the topology.",
                    nameof(mapping));
            normalized[pair.Key] = logicalIds;
        }

        return new CoreTopology(
            new ReadOnlyDictionary<int, IReadOnlyList<int>>(normalized));
    }
}

public sealed record CoreCcdTopology(IReadOnlyDictionary<int, int> PhysicalCoreToCcd)
{
    public int CcdCount => PhysicalCoreToCcd.Values.DefaultIfEmpty(-1).Max() + 1;

    public int CcdFor(int physicalCoreId) => PhysicalCoreToCcd[physicalCoreId];

    public IReadOnlyList<int> CoreIdsFor(int ccdId) =>
        PhysicalCoreToCcd
            .Where(pair => pair.Value == ccdId)
            .Select(pair => pair.Key)
            .Order()
            .ToArray();

    public static CoreCcdTopology Create(
        CoreTopology topology,
        int ccdCount,
        IReadOnlyDictionary<int, int> mapping)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        if (ccdCount is < 1 or > 2)
            throw new ArgumentOutOfRangeException(
                nameof(ccdCount),
                "CurveAlign supports one or two CCDs.");
        if (!mapping.Keys.Order().SequenceEqual(topology.PhysicalCoreIds))
            throw new ArgumentException(
                "CCD mapping must contain every physical core exactly once.",
                nameof(mapping));
        if (mapping.Values.Any(ccd => ccd < 0 || ccd >= ccdCount) ||
            Enumerable.Range(0, ccdCount).Any(ccd => !mapping.Values.Contains(ccd)))
            throw new ArgumentException(
                "CCD identifiers must be contiguous and every CCD must contain a core.",
                nameof(mapping));
        return new CoreCcdTopology(
            new ReadOnlyDictionary<int, int>(
                mapping.OrderBy(pair => pair.Key)
                    .ToDictionary(pair => pair.Key, pair => pair.Value)));
    }

    public static CoreCcdTopology ForSingleCcd(CoreTopology topology) =>
        Create(
            topology,
            1,
            topology.PhysicalCoreIds.ToDictionary(core => core, _ => 0));
}

public sealed record RankedCore(
    int PhysicalCoreId,
    IReadOnlyList<int> LogicalCpuIds,
    int Rank,
    double? QualityScore,
    bool IsGoldCore,
    bool IsSilverCore,
    string Source)
{
    public int CcdId { get; init; }
}

public sealed record VoltageSensor(
    string SensorId,
    string HardwareName,
    string SensorName,
    string SensorType,
    double? CurrentValueV,
    string Provider)
{
    public string HardwareId { get; init; } = "";
    public string HardwareType { get; init; } = "";
    public long UpdateSequence { get; init; }
    public bool VoltageCandidate { get; init; }
}

public sealed record VoltageSample(
    long MonotonicNanoseconds,
    DateTimeOffset WallTimeUtc,
    double VoltageV,
    string SensorId,
    string Provider)
{
    public long Sequence { get; init; }
    public long UpdateSequence { get; init; }
    public bool ValueChanged { get; init; }
}

public sealed record VoltageStatistics(
    int SampleCount,
    double MinimumV,
    double MaximumV,
    double MeanV,
    double MedianV,
    double TrimmedMeanV,
    double StandardDeviationV,
    double AverageIntervalMilliseconds,
    double MaximumIntervalMilliseconds);

public sealed record CandidateMeasurement(
    int PhysicalCoreId,
    int Offset,
    double RepresentativeVoltageV,
    double ReferenceVoltageV,
    double AbsoluteErrorV,
    VoltageStatistics Statistics,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<VoltageSample> Samples);

public sealed record CoreAlignmentResult(
    int PhysicalCoreId,
    IReadOnlyList<int> LogicalCpuIds,
    int QualityRank,
    bool IsGoldCore,
    bool IsSilverCore,
    int CalculatedOffset,
    double MeasuredVoltageV,
    double ReferenceVoltageV,
    double VoltageDeltaV,
    bool Matched,
    MatchStatus Status,
    IReadOnlyList<CandidateMeasurement> Measurements)
{
    public int CcdId { get; init; }
}

public sealed record CcdAlignmentResult(
    int CcdId,
    int ReferenceCoreId,
    double ReferenceVoltageV,
    IReadOnlyList<int> CoreRanking);

public sealed record ZeroOffsetBaselineResult(
    int CcdId,
    int PhysicalCoreId,
    CandidateMeasurement Measurement,
    DateTimeOffset CompletedAtUtc);

public sealed record VoltageProfileCoreResult(
    int PhysicalCoreId,
    int Offset,
    double? MeasuredVoltageV,
    double TargetVoltageV,
    double? VoltageDeltaV,
    MatchStatus Status,
    IReadOnlyList<CandidateMeasurement> Measurements);

public sealed record VoltageProfileResult(
    double TargetVoltageV,
    bool IsDefaultProfile,
    IReadOnlyList<VoltageProfileCoreResult> Results,
    DateTimeOffset CompletedAtUtc)
{
    public int CcdId { get; init; }
}

public sealed record AlignmentSessionResult(
    string SessionId,
    CpuInfo Cpu,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    int ReferenceCoreId,
    double ReferenceVoltageV,
    IReadOnlyList<CoreAlignmentResult> Results,
    string Status,
    string SensorId,
    IReadOnlyList<int> CoreRanking,
    bool RestoredToZero,
    int? OriginalFmaxMhz,
    int? TestFmaxMhz,
    bool RestoredFmax
    , IReadOnlyList<VoltageProfileResult> VoltageProfiles
    )
{
    // Retained for the schema-v2 compatibility field. This is true only when
    // every restored core is actually CO=0; exact pre-run restoration is
    // represented independently because valid firmware layouts may be positive.
    public bool RestoredOriginalHardwareState { get; init; }
    // OriginalFmaxMhz remains the schema-v2 name for compatibility. It is the
    // live FMax observed immediately before this run, not necessarily the
    // value selected as the post-run restore target.
    public int? PreRunFmaxMhz => OriginalFmaxMhz;
    public int? RestoreTargetFmaxMhz { get; init; }
    public int? RestoredFmaxMhz { get; init; }
    public string FmaxRestoreSource { get; init; } = "not_applicable";
    public bool RestoredOriginalFmax =>
        RestoredFmax &&
        OriginalFmaxMhz is not null &&
        RestoredFmaxMhz == OriginalFmaxMhz;
    public IReadOnlyDictionary<int, int> InitialOffsets { get; init; } =
        new Dictionary<int, int>();
    public IReadOnlyDictionary<int, int> RestoredOffsets { get; init; } =
        new Dictionary<int, int>();
    public int CcdCount { get; init; } = 1;
    public IReadOnlyList<CcdAlignmentResult> CcdResults { get; init; } = [];
    public IReadOnlyList<ZeroOffsetBaselineResult> ZeroOffsetBaselines { get; init; } = [];
    public IReadOnlyList<ZeroOffsetBaselineResult> RankingBaselines { get; init; } = [];
    public IReadOnlyList<VoltageProfileResult> AlignedStartingProfiles { get; init; } = [];
}
