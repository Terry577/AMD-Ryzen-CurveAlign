import pytest

from curvealign.application.state_machine import SessionStateMachine
from curvealign.domain.enums import SessionState
from curvealign.domain.errors import InvalidStateTransitionError


def test_known_happy_path_transitions() -> None:
    machine = SessionStateMachine()
    for state in (
        SessionState.PREFLIGHT,
        SessionState.SAVING_INITIAL_STATE,
        SessionState.RESETTING_TO_ZERO,
        SessionState.STARTING_SENSOR,
        SessionState.CALIBRATING_SENSOR,
        SessionState.RANKING_CORES,
        SessionState.STARTING_WORKLOAD,
        SessionState.MEASURING_REFERENCE,
        SessionState.SAVING_RESULT,
        SessionState.RESTORING_ZERO,
        SessionState.EXPORTING,
        SessionState.COMPLETED,
    ):
        machine.transition(state)
    assert machine.state is SessionState.COMPLETED


def test_invalid_transition_is_rejected() -> None:
    machine = SessionStateMachine()
    with pytest.raises(InvalidStateTransitionError):
        machine.transition(SessionState.COMPLETED)
