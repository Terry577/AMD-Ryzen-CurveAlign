// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.ObjectModel;

namespace CurveAlign.Core.Domain;

public sealed record ResultApplicationCandidate
{
    public required string Id { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required string SourceKind { get; init; }
    public required string SourceReportPath { get; init; }
    public required string CpuManufacturer { get; init; }
    public required string CpuModel { get; init; }
    public required int PhysicalCoreCount { get; init; }
    public required int LogicalProcessorCount { get; init; }
    public required int CcdCount { get; init; }
    public required IReadOnlyDictionary<int, int> CoreToCcd { get; init; }
    public required IReadOnlyDictionary<int, int> Offsets { get; init; }
    public required IReadOnlyDictionary<int, double> TargetVoltagesByCcd { get; init; }
    public int? FmaxMhz { get; init; }
    public double? ObservedVoltageV { get; init; }
    public DateTimeOffset? ObservedVoltageAtUtc { get; init; }
    public string ObservedVoltageSensorId { get; init; } = "";
    public string ObservedVoltageSensorName { get; init; } = "";
    public Guid? LocalConfigurationId { get; init; }
    public long? LocalRevision { get; init; }
    public string AlgorithmVersion { get; init; } = "";
    public bool ApplyFmax { get; init; }
    public string ConfigurationName { get; init; } = "";
}

public sealed record AppliedConfiguration
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public string BootBackend { get; init; } = "";
    public string BootExecutable { get; init; } = "";
    public DateTimeOffset SavedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string EnvironmentId { get; init; } = "";
    public string CpuManufacturer { get; init; } = "";
    public string CpuModel { get; init; } = "";
    public int PhysicalCoreCount { get; init; }
    public int LogicalProcessorCount { get; init; }
    public int CcdCount { get; init; }
    public IReadOnlyDictionary<int, int> CoreToCcd { get; init; } =
        new ReadOnlyDictionary<int, int>(new Dictionary<int, int>());
    public IReadOnlyDictionary<int, int> Offsets { get; init; } =
        new ReadOnlyDictionary<int, int>(new Dictionary<int, int>());
    public int? FmaxMhz { get; init; }
    public bool ApplyFmax { get; init; }
    public Guid? LocalConfigurationId { get; init; }
    public long? LocalRevision { get; init; }
    public string AlgorithmVersion { get; init; } = "";
    public string LocalConfigurationName { get; init; } = "";
    public string SourceKind { get; init; } = "";
    public string SourceReportPath { get; init; } = "";
    public DateTimeOffset? SourceCompletedAtUtc { get; init; }
    public IReadOnlyDictionary<int, double> TargetVoltagesByCcd { get; init; } =
        new ReadOnlyDictionary<int, double>(new Dictionary<int, double>());
    public double? ObservedVoltageV { get; init; }
    public DateTimeOffset? ObservedVoltageAtUtc { get; init; }
    public string ObservedVoltageSensorId { get; init; } = "";
    public string ObservedVoltageSensorName { get; init; } = "";
}

public sealed record HardwareConfigurationApplyResult(
    IReadOnlyDictionary<int, int> PreviousOffsets,
    IReadOnlyDictionary<int, int> AppliedOffsets,
    int? PreviousFmaxMhz,
    int? AppliedFmaxMhz);

public sealed record HardwareConfigurationSnapshot(
    IReadOnlyDictionary<int, int> Offsets,
    int? FmaxMhz);

public sealed class HardwareConfigurationApplyException(
    string message,
    Exception operationError,
    bool rollbackSucceeded,
    Exception? rollbackError = null) : Exception(message, operationError)
{
    public bool RollbackSucceeded { get; } = rollbackSucceeded;
    public Exception? RollbackError { get; } = rollbackError;
}
