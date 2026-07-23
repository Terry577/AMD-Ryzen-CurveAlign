"""Domain enumerations."""

from enum import Enum


class MatchStatus(Enum):
    """Outcome for one physical core."""

    MATCHED = "matched"
    NEAREST_MATCH = "nearest_match"
    LIMIT_REACHED = "limit_reached"
    MEASUREMENT_UNSTABLE = "measurement_unstable"
    SENSOR_FAILURE = "sensor_failure"
    CANCELLED = "cancelled"
    FAILED = "failed"


class SessionState(Enum):
    """Explicit alignment session states."""

    IDLE = "idle"
    PREFLIGHT = "preflight"
    SAVING_INITIAL_STATE = "saving_initial_state"
    RESETTING_TO_ZERO = "resetting_to_zero"
    STARTING_SENSOR = "starting_sensor"
    CALIBRATING_SENSOR = "calibrating_sensor"
    RANKING_CORES = "ranking_cores"
    STARTING_WORKLOAD = "starting_workload"
    MEASURING_REFERENCE = "measuring_reference"
    TESTING_CORE = "testing_core"
    APPLYING_CANDIDATE = "applying_candidate"
    SETTLING = "settling"
    SAMPLING = "sampling"
    EVALUATING = "evaluating"
    SAVING_RESULT = "saving_result"
    RESTORING_ZERO = "restoring_zero"
    EXPORTING = "exporting"
    COMPLETED = "completed"
    CANCELLED = "cancelled"
    FAILED = "failed"
