"""Strict session-state transition validation."""

from dataclasses import dataclass

from curvealign.domain.enums import SessionState
from curvealign.domain.errors import InvalidStateTransitionError

_ALLOWED: dict[SessionState, frozenset[SessionState]] = {
    SessionState.IDLE: frozenset({SessionState.PREFLIGHT}),
    SessionState.PREFLIGHT: frozenset(
        {SessionState.SAVING_INITIAL_STATE, SessionState.RESTORING_ZERO, SessionState.FAILED}
    ),
    SessionState.SAVING_INITIAL_STATE: frozenset(
        {SessionState.RESETTING_TO_ZERO, SessionState.RESTORING_ZERO}
    ),
    SessionState.RESETTING_TO_ZERO: frozenset(
        {SessionState.STARTING_SENSOR, SessionState.RESTORING_ZERO}
    ),
    SessionState.STARTING_SENSOR: frozenset(
        {SessionState.CALIBRATING_SENSOR, SessionState.RESTORING_ZERO}
    ),
    SessionState.CALIBRATING_SENSOR: frozenset(
        {SessionState.RANKING_CORES, SessionState.RESTORING_ZERO}
    ),
    SessionState.RANKING_CORES: frozenset(
        {SessionState.STARTING_WORKLOAD, SessionState.RESTORING_ZERO}
    ),
    SessionState.STARTING_WORKLOAD: frozenset(
        {SessionState.MEASURING_REFERENCE, SessionState.TESTING_CORE, SessionState.RESTORING_ZERO}
    ),
    SessionState.MEASURING_REFERENCE: frozenset(
        {
            SessionState.APPLYING_CANDIDATE,
            SessionState.SAVING_RESULT,
            SessionState.RESTORING_ZERO,
        }
    ),
    SessionState.TESTING_CORE: frozenset(
        {
            SessionState.APPLYING_CANDIDATE,
            SessionState.MEASURING_REFERENCE,
            SessionState.SAVING_RESULT,
            SessionState.RESTORING_ZERO,
        }
    ),
    SessionState.APPLYING_CANDIDATE: frozenset(
        {SessionState.SETTLING, SessionState.RESTORING_ZERO}
    ),
    SessionState.SETTLING: frozenset({SessionState.SAMPLING, SessionState.RESTORING_ZERO}),
    SessionState.SAMPLING: frozenset({SessionState.EVALUATING, SessionState.RESTORING_ZERO}),
    SessionState.EVALUATING: frozenset(
        {
            SessionState.APPLYING_CANDIDATE,
            SessionState.MEASURING_REFERENCE,
            SessionState.SAVING_RESULT,
            SessionState.RESTORING_ZERO,
        }
    ),
    SessionState.SAVING_RESULT: frozenset(
        {SessionState.TESTING_CORE, SessionState.STARTING_WORKLOAD, SessionState.RESTORING_ZERO}
    ),
    SessionState.RESTORING_ZERO: frozenset(
        {
            SessionState.EXPORTING,
            SessionState.CANCELLED,
            SessionState.FAILED,
        }
    ),
    SessionState.EXPORTING: frozenset({SessionState.COMPLETED, SessionState.FAILED}),
    SessionState.COMPLETED: frozenset(),
    SessionState.CANCELLED: frozenset(),
    SessionState.FAILED: frozenset(),
}


@dataclass
class SessionStateMachine:
    """Mutable state holder with an explicit legal-transition graph."""

    state: SessionState = SessionState.IDLE

    def transition(self, target: SessionState) -> None:
        """Move to a legal target state or raise."""
        if target not in _ALLOWED[self.state]:
            raise InvalidStateTransitionError(
                f"invalid session transition: {self.state.value} -> {target.value}"
            )
        self.state = target
