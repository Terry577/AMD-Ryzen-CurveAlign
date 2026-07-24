from datetime import UTC, datetime, timedelta

import pytest

from curvealign.algorithm.sampling import calculate_voltage_statistics
from curvealign.domain.errors import MeasurementError, MeasurementUnstableError
from curvealign.domain.models import VoltageSample


def samples(values: list[float], interval_ms: int = 150) -> list[VoltageSample]:
    start = datetime(2026, 1, 1, tzinfo=UTC)
    return [
        VoltageSample(
            monotonic_ns=(index + 1) * interval_ms * 1_000_000,
            wall_time_utc=start + timedelta(milliseconds=(index + 1) * interval_ms),
            voltage_v=value,
            sensor_id="test",
            provider="test",
        )
        for index, value in enumerate(values)
    ]


def test_statistics_include_robust_trimmed_mean_and_actual_intervals() -> None:
    result = calculate_voltage_statistics(
        samples([1.0, 1.2, 1.2, 1.2, 1.2, 1.2, 1.2, 1.2, 1.2, 1.4]),
        minimum_valid_samples=10,
        maximum_stddev_v=0.2,
    )
    assert result.mean_v == pytest.approx(1.2)
    assert result.median_v == 1.2
    assert result.trimmed_mean_v == pytest.approx(1.2)
    assert result.sample_count == 10
    assert result.average_interval_ms == 150.0
    assert result.maximum_interval_ms == 150.0


def test_unstable_window_is_rejected() -> None:
    with pytest.raises(MeasurementUnstableError):
        calculate_voltage_statistics(
            samples([1.20, 1.25, 1.30, 1.20, 1.30]),
            minimum_valid_samples=5,
            maximum_stddev_v=0.006,
        )


def test_duplicate_monotonic_timestamp_is_rejected() -> None:
    observations = samples([1.2, 1.2])
    observations[1] = VoltageSample(
        monotonic_ns=observations[0].monotonic_ns,
        wall_time_utc=observations[1].wall_time_utc,
        voltage_v=1.2,
        sensor_id="test",
        provider="test",
    )
    with pytest.raises(MeasurementError):
        calculate_voltage_statistics(
            observations,
            minimum_valid_samples=2,
            maximum_stddev_v=0.006,
        )
