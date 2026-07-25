"""Target-voltage ladder helpers for optional CO limit profiling."""

from decimal import ROUND_FLOOR, Decimal

INITIAL_TARGET_GRID = Decimal("0.05")
FOLLOWING_TARGET_STEP = Decimal("0.02")


def next_lower_target_voltage(measured_voltage_v: float) -> float:
    """Return the next strictly lower 50 mV target for the first profile."""
    if measured_voltage_v <= 0:
        raise ValueError("measured voltage must be positive")
    measured = Decimal(str(measured_voltage_v))
    target = (measured / INITIAL_TARGET_GRID).to_integral_value(
        rounding=ROUND_FLOOR
    ) * INITIAL_TARGET_GRID
    if target >= measured:
        target -= INITIAL_TARGET_GRID
    if target <= 0:
        raise ValueError("no positive lower target voltage is available")
    return float(target.quantize(Decimal("0.01")))


def following_target_voltage(current_target_v: float) -> float:
    """Return the next 20 mV target after the first profile."""
    current = Decimal(str(current_target_v))
    target = current - FOLLOWING_TARGET_STEP
    if target <= 0:
        raise ValueError("no positive lower target voltage is available")
    return float(target.quantize(Decimal("0.01")))
