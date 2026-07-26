"""Voltage tolerance and nearest-candidate selection."""

import math
from collections.abc import Sequence

from curvealign.domain.models import CandidateMeasurement


def voltage_error(measured_voltage_v: float, reference_voltage_v: float) -> float:
    """Return a finite absolute voltage error."""
    if not math.isfinite(measured_voltage_v) or not math.isfinite(reference_voltage_v):
        raise ValueError("voltages must be finite")
    return abs(measured_voltage_v - reference_voltage_v)


def is_voltage_match(
    measured_voltage_v: float,
    reference_voltage_v: float,
    tolerance_v: float,
) -> bool:
    """Return whether a measured voltage is within an inclusive tolerance."""
    if not math.isfinite(tolerance_v) or tolerance_v <= 0:
        raise ValueError("tolerance must be finite and positive")
    error = voltage_error(measured_voltage_v, reference_voltage_v)
    return error <= tolerance_v or math.isclose(
        error,
        tolerance_v,
        rel_tol=0.0,
        abs_tol=1e-12,
    )


def select_nearest_candidate(
    candidates: Sequence[CandidateMeasurement],
) -> CandidateMeasurement:
    """Select minimum error, breaking exact ties toward the offset closest to zero."""
    if not candidates:
        raise ValueError("at least one candidate is required")
    return min(candidates, key=lambda item: (item.absolute_error_v, -item.offset))


def crossed_reference(
    previous: CandidateMeasurement,
    current: CandidateMeasurement,
) -> bool:
    """Return whether consecutive candidates straddle the same reference."""
    if not math.isclose(
        previous.reference_voltage_v,
        current.reference_voltage_v,
        rel_tol=0.0,
        abs_tol=1e-12,
    ):
        return False
    previous_delta = previous.representative_voltage_v - previous.reference_voltage_v
    current_delta = current.representative_voltage_v - current.reference_voltage_v
    return previous_delta * current_delta < 0
