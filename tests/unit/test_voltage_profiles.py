import pytest

from curvealign.algorithm.voltage_profiles import (
    following_target_voltage,
    next_lower_target_voltage,
)


@pytest.mark.parametrize(
    ("measured", "expected"),
    (
        (1.2302, 1.20),
        (1.2216, 1.20),
        (1.2800, 1.25),
        (1.1700, 1.15),
        (1.2000, 1.15),
    ),
)
def test_first_target_uses_strict_50_mv_grid(
    measured: float,
    expected: float,
) -> None:
    assert next_lower_target_voltage(measured) == expected


def test_following_target_is_20_mv_lower() -> None:
    assert following_target_voltage(1.20) == 1.18
    assert following_target_voltage(1.18) == 1.16


@pytest.mark.parametrize("voltage", (0.0, -1.0))
def test_target_voltage_must_remain_positive(voltage: float) -> None:
    with pytest.raises(ValueError):
        next_lower_target_voltage(voltage)
