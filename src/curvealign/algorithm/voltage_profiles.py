"""Target-voltage ladder helpers for optional CO limit profiling."""

from decimal import ROUND_FLOOR, Decimal

TARGET_VOLTAGE_STEP = Decimal("0.05")


def next_lower_target_voltage(measured_voltage_v: float) -> float:
    """Return the next strictly lower 50 mV target on a two-decimal grid."""
    if measured_voltage_v <= 0:
        raise ValueError("measured voltage must be positive")
    measured = Decimal(str(measured_voltage_v))
    target = (measured / TARGET_VOLTAGE_STEP).to_integral_value(
        rounding=ROUND_FLOOR
    ) * TARGET_VOLTAGE_STEP
    if target >= measured:
        target -= TARGET_VOLTAGE_STEP
    if target <= 0:
        raise ValueError("no positive lower target voltage is available")
    return float(target.quantize(Decimal("0.01")))


def following_target_voltage(current_target_v: float) -> float:
    """Return the next 50 mV target below an existing ladder target."""
    current = Decimal(str(current_target_v))
    target = current - TARGET_VOLTAGE_STEP
    if target <= 0:
        raise ValueError("no positive lower target voltage is available")
    return float(target.quantize(Decimal("0.01")))
