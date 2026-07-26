from datetime import UTC, datetime

from curvealign.algorithm.matching import (
    crossed_reference,
    is_voltage_match,
    select_nearest_candidate,
)
from curvealign.domain.models import CandidateMeasurement, VoltageStatistics

STATS = VoltageStatistics(15, 1.2, 1.3, 1.25, 1.25, 1.25, 0.001, 150.0, 151.0)


def measurement(offset: int, voltage: float, reference: float = 1.225) -> CandidateMeasurement:
    return CandidateMeasurement(
        physical_core_id=0,
        offset=offset,
        representative_voltage_v=voltage,
        reference_voltage_v=reference,
        absolute_error_v=abs(voltage - reference),
        statistics=STATS,
        captured_at_utc=datetime.now(UTC),
        samples=(),
    )


def test_tolerance_is_inclusive_without_float_equality() -> None:
    assert is_voltage_match(1.228, 1.225, 0.003)
    assert is_voltage_match(1.222, 1.225, 0.003)
    assert not is_voltage_match(1.229, 1.225, 0.003)


def test_crossing_selects_nearest_point() -> None:
    above = measurement(-6, 1.229)
    below = measurement(-7, 1.223)
    assert crossed_reference(above, below)
    assert crossed_reference(below, above)
    assert select_nearest_candidate([above, below]).offset == -7


def test_different_references_do_not_form_a_crossing() -> None:
    below = measurement(-7, 1.223)
    above_different_reference = measurement(-6, 1.229, reference=1.230)
    assert not crossed_reference(below, above_different_reference)


def test_exact_error_tie_chooses_more_conservative_offset() -> None:
    above = measurement(-6, 1.228)
    below = measurement(-7, 1.222)
    assert select_nearest_candidate([below, above]).offset == -6
