import csv
from datetime import UTC, datetime, timedelta

import pytest

from curvealign.diagnostics.hwinfo import (
    TimedVoltage,
    compare_hwinfo,
    load_curvealign_sensor_csv,
    load_hwinfo_csv,
)


def observations(
    values: list[float],
    *,
    offset_seconds: float = 0.0,
) -> list[TimedVoltage]:
    start = datetime(2026, 7, 23, 12, tzinfo=UTC) + timedelta(seconds=offset_seconds)
    return [
        TimedVoltage(start + timedelta(seconds=index), value) for index, value in enumerate(values)
    ]


def test_hwinfo_comparison_matches_values_and_trends() -> None:
    curve = observations([1.20, 1.22, 1.21, 1.24, 1.23])
    manual = observations([1.201, 1.221, 1.211, 1.241, 1.231])
    summary = compare_hwinfo(curve, manual)
    assert summary.matched_points == 5
    assert summary.mean_absolute_error_v == pytest.approx(0.001)
    assert summary.trend_direction_agreement_ratio == 1.0
    assert summary.rise_event_agreement_ratio == 1.0
    assert summary.fall_event_agreement_ratio == 1.0
    assert summary.correlation_coefficient == pytest.approx(1.0)
    assert not summary.possibly_different_sensor_type


def test_time_offset_is_estimated_and_different_sensor_flagged() -> None:
    curve = observations([1.20, 1.21, 1.22, 1.23, 1.24])
    delayed = observations([1.20, 1.21, 1.22, 1.23, 1.24], offset_seconds=-0.3)
    summary = compare_hwinfo(curve, delayed, maximum_distance_seconds=0.1)
    assert summary.estimated_time_offset_seconds == pytest.approx(0.3)

    different = compare_hwinfo(curve, observations([1.0, 1.0, 1.0, 1.0, 1.0]))
    assert different.possibly_different_sensor_type
    assert different.correlation_coefficient is None


def test_csv_parsers_and_invalid_inputs(tmp_path) -> None:
    hwinfo = tmp_path / "hwinfo.csv"
    with hwinfo.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["timestamp", "hwinfo_voltage_v"])
        writer.writerow(["2026-07-23T12:00:00+00:00", "1.2"])
        writer.writerow(["2026-07-23T12:00:01+00:00", "1.21"])
    assert len(load_hwinfo_csv(hwinfo)) == 2

    curve = tmp_path / "curve.csv"
    with curve.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["wall_time_utc", "voltage_v"])
        writer.writerow(["2026-07-23T12:00:00+00:00", "1.2"])
        writer.writerow(["2026-07-23T12:00:01+00:00", "1.21"])
    assert len(load_curvealign_sensor_csv(curve)) == 2

    bad = tmp_path / "bad.csv"
    bad.write_text("wrong,column\n1,2\n", encoding="utf-8")
    with pytest.raises(ValueError, match="requires"):
        load_hwinfo_csv(bad)
    with pytest.raises(ValueError, match="requires"):
        load_curvealign_sensor_csv(bad)
    with pytest.raises(ValueError, match="at least two"):
        compare_hwinfo(observations([1.2]), observations([1.2, 1.3]))
    with pytest.raises(ValueError, match="timezone"):
        compare_hwinfo(
            [TimedVoltage(datetime(2026, 1, 1), 1.2), *observations([1.3])],
            observations([1.2, 1.3]),
        )
