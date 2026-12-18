// SPDX-License-Identifier: GPL-3.0-only
namespace CurveAlign.Core.Domain;

public enum MatchStatus
{
    Matched,
    NearestMatch,
    LimitReached,
    MeasurementUnstable,
    SensorFailure,
    Cancelled,
    Failed,
}

public enum SessionState
{
    Idle,
    Preflight,
    SavingInitialState,
    ResettingToZero,
    StartingSensor,
    CalibratingSensor,
    RankingCores,
    StartingWorkload,
    MeasuringReference,
    TestingCore,
    ApplyingCandidate,
    Settling,
    Sampling,
    Evaluating,
    SavingResult,
    RestoringZero,
    Exporting,
    Completed,
    Cancelled,
    Failed,
}

public enum SamplingPreset { Fast, Standard, Precise, Custom }
public enum CoFloorPreset { Low, Medium, High, Custom }
public enum SmuBackendKind { Arca, Legacy }
public enum VoltageSourceKind { Smu, SensorHelper }
public enum UiLanguage { System, ZhCn, English }
