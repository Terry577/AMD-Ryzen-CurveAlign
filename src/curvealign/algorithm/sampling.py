"""Voltage sample-window validation and statistics."""

import math
import statistics
from collections.abc import Sequence
from itertools import pairwise

from curvealign.domain.errors import MeasurementError, MeasurementUnstableError
from curvealign.domain.models import VoltageSample, VoltageStatistics

TRIM_FRACTION = 0.10


def _trimmed_mean(values: Sequence[float]) -> float:
    """Average the central distribution after removing 10% from each tail."""
    ordered = sorted(values)
    trim_count = math.floor(len(ordered) * TRIM_FRACTION)
    central = ordered[trim_count : len(ordered) - trim_count] if trim_count else ordered
    return statistics.fmean(central)


def calculate_voltage_statistics(
    samples: Sequence[VoltageSample],
    *,
    minimum_valid_samples: int,
    maximum_stddev_v: float,
) -> VoltageStatistics:
    """Validate a time-ordered sample window and calculate its voltage statistics."""
    if minimum_valid_samples < 2:
        raise ValueError("minimum_valid_samples must be at least 2")
    if maximum_stddev_v <= 0 or not math.isfinite(maximum_stddev_v):
        raise ValueError("maximum_stddev_v must be finite and positive")
    if len(samples) < minimum_valid_samples:
        raise MeasurementError(
            f"received {len(samples)} samples; need at least {minimum_valid_samples}"
        )

    timestamps = [sample.monotonic_ns for sample in samples]
    if any(later <= earlier for earlier, later in pairwise(timestamps)):
        raise MeasurementError("sample monotonic timestamps must be strictly increasing")

    values = [sample.voltage_v for sample in samples]
    if any(not math.isfinite(value) or value <= 0.0 for value in values):
        raise MeasurementError("sample voltages must be finite and positive")

    intervals_ms = [(later - earlier) / 1_000_000 for earlier, later in pairwise(timestamps)]
    stddev_v = statistics.pstdev(values)
    result = VoltageStatistics(
        sample_count=len(samples),
        minimum_v=min(values),
        maximum_v=max(values),
        mean_v=statistics.fmean(values),
        median_v=statistics.median(values),
        trimmed_mean_v=_trimmed_mean(values),
        stddev_v=stddev_v,
        average_interval_ms=statistics.fmean(intervals_ms),
        maximum_interval_ms=max(intervals_ms),
    )
    if result.stddev_v > maximum_stddev_v:
        raise MeasurementUnstableError(
            f"sample standard deviation {result.stddev_v:.6f} V exceeds {maximum_stddev_v:.6f} V"
        )
    return result
