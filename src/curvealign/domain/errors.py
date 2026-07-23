"""CurveAlign exception hierarchy."""


class CurveAlignError(Exception):
    """Base class for expected CurveAlign failures."""


class OffsetOutOfRangeError(CurveAlignError, ValueError):
    """A CO offset violates the immutable v0.1 range."""


class InvalidStateTransitionError(CurveAlignError):
    """The session state machine rejected a transition."""


class MeasurementError(CurveAlignError):
    """A sample window cannot be used."""


class MeasurementUnstableError(MeasurementError):
    """A sample window exceeds the configured standard deviation."""


class SensorStaleError(MeasurementError):
    """The sensor did not provide a fresh sample in time."""


class BackendError(CurveAlignError):
    """The SMU backend command or response failed."""


class CancellationRequested(CurveAlignError):
    """Cooperative cancellation was requested."""
