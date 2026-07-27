using CurveAlign.Core.Domain;

namespace CurveAlign.Core.Application;

public sealed class SessionStateMachine
{
    private static readonly IReadOnlyDictionary<SessionState, IReadOnlySet<SessionState>> Allowed =
        new Dictionary<SessionState, IReadOnlySet<SessionState>>
        {
            [SessionState.Idle] = Set(SessionState.Preflight),
            [SessionState.Preflight] = Set(SessionState.SavingInitialState, SessionState.RestoringZero),
            [SessionState.SavingInitialState] = Set(SessionState.ResettingToZero, SessionState.RestoringZero),
            [SessionState.ResettingToZero] = Set(SessionState.StartingSensor, SessionState.RestoringZero),
            [SessionState.StartingSensor] = Set(SessionState.CalibratingSensor, SessionState.RestoringZero),
            [SessionState.CalibratingSensor] = Set(SessionState.RankingCores, SessionState.RestoringZero),
            [SessionState.RankingCores] = Set(SessionState.StartingWorkload, SessionState.RestoringZero),
            [SessionState.StartingWorkload] = Set(SessionState.MeasuringReference, SessionState.RestoringZero),
            [SessionState.MeasuringReference] = Set(SessionState.ApplyingCandidate, SessionState.SavingResult, SessionState.RestoringZero),
            [SessionState.TestingCore] = Set(SessionState.ApplyingCandidate, SessionState.MeasuringReference, SessionState.SavingResult, SessionState.RestoringZero),
            [SessionState.ApplyingCandidate] = Set(SessionState.Settling, SessionState.RestoringZero),
            [SessionState.Settling] = Set(SessionState.Sampling, SessionState.RestoringZero),
            [SessionState.Sampling] = Set(SessionState.Evaluating, SessionState.RestoringZero),
            [SessionState.Evaluating] = Set(SessionState.ApplyingCandidate, SessionState.SavingResult, SessionState.RestoringZero),
            [SessionState.SavingResult] = Set(SessionState.TestingCore, SessionState.StartingWorkload, SessionState.RestoringZero),
            [SessionState.RestoringZero] = Set(SessionState.Exporting, SessionState.Cancelled, SessionState.Failed),
            [SessionState.Exporting] = Set(SessionState.Completed, SessionState.Failed),
            [SessionState.Completed] = new HashSet<SessionState>(),
            [SessionState.Cancelled] = new HashSet<SessionState>(),
            [SessionState.Failed] = new HashSet<SessionState>(),
        };

    public SessionState State { get; private set; } = SessionState.Idle;

    public void Transition(SessionState target)
    {
        if (!Allowed[State].Contains(target))
            throw new InvalidOperationException($"Invalid session transition: {State} -> {target}");
        State = target;
    }

    private static HashSet<SessionState> Set(params SessionState[] states) =>
        new HashSet<SessionState>(states);
}
