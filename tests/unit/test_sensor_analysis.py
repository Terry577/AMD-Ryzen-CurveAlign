import json
from datetime import UTC, datetime, timedelta

import pytest

from curvealign.diagnostics.models import DiagnosticStatus, SensorBenchmarkSample
from curvealign.diagnostics.sensor_analysis import analyze_sensor_samples, percentile
from curvealign.domain.errors import MeasurementError
from curvealign.infrastructure.sensors.helper_client import (
    parse_sensor_description,
    parse_voltage_reading,
    sensor_ids,
)


def make_samples(
    count: int,
    *,
    interval_ms: int = 150,
    refresh_every: int = 1,
    sequences: list[int] | None = None,
) -> list[SensorBenchmarkSample]:
    wall = datetime(2026, 7, 23, tzinfo=UTC)
    return [
        SensorBenchmarkSample(
            requested_at_ns=index * interval_ms * 1_000_000,
            received_at_ns=index * interval_ms * 1_000_000 + 2_000_000,
            helper_monotonic_ns=index * interval_ms * 1_000_000,
            wall_time_utc=wall + timedelta(milliseconds=index * interval_ms),
            sequence=sequences[index] if sequences else index + 1,
            update_sequence=index + 10,
            voltage_v=1.2 + (index // refresh_every) * 0.001,
            changed=index == 0 or index % refresh_every == 0,
        )
        for index in range(count)
    ]


def test_percentile_and_150ms_changing_sensor_pass() -> None:
    assert percentile([0.0, 10.0], 0.95) == 9.5
    summary = analyze_sensor_samples(make_samples(20), target_interval_ms=150)
    assert summary.mean_interval_ms == 150.0
    assert summary.p95_interval_ms == 150.0
    assert summary.polling_status is DiagnosticStatus.PASS
    assert summary.refresh_status is DiagnosticStatus.PASS
    assert summary.lost_sequence_count == 0


def test_1000ms_cached_sensor_fails_refresh_not_polling() -> None:
    summary = analyze_sensor_samples(
        make_samples(30, refresh_every=7),
        target_interval_ms=150,
    )
    assert summary.polling_status is DiagnosticStatus.PASS
    assert summary.likely_refresh_interval_ms == 1050.0
    assert summary.refresh_status is DiagnosticStatus.FAIL
    assert summary.longest_repeated_value_run == 7


def test_fixed_sensor_is_unverified_and_sequence_gaps_fail_polling() -> None:
    fixed = make_samples(8, refresh_every=100)
    summary = analyze_sensor_samples(fixed, target_interval_ms=150)
    assert summary.refresh_status is DiagnosticStatus.UNVERIFIED

    sequences = [1, 2, 4, 4, 3, 6, 7, 8]
    broken = analyze_sensor_samples(
        make_samples(8, sequences=sequences),
        target_interval_ms=150,
    )
    assert broken.lost_sequence_count == 3
    assert broken.duplicate_sequence_count == 2
    assert broken.polling_status is DiagnosticStatus.FAIL


def test_empty_and_slow_samples_fail_without_crashing() -> None:
    empty = analyze_sensor_samples([], target_interval_ms=150)
    assert empty.valid_samples == 0
    assert empty.polling_status is DiagnosticStatus.FAIL
    assert empty.longest_repeated_value_run == 0
    with pytest.raises(ValueError):
        analyze_sensor_samples([], target_interval_ms=0)
    with pytest.raises(ValueError):
        percentile([], 0.95)
    with pytest.raises(ValueError):
        percentile([1.0], 1.1)


def test_helper_protocol_parsing_and_candidate_identity() -> None:
    sensor = {
        "kind": "sensor",
        "hardware_id": "/cpu/0",
        "hardware_name": "AMD Ryzen",
        "hardware_type": "Cpu",
        "sensor_id": "/cpu/0/voltage/0",
        "sensor_name": "CPU Core",
        "sensor_type": "Voltage",
        "update_sequence": 2,
    }
    assert parse_sensor_description(json.dumps(sensor))["sensor_id"] == sensor["sensor_id"]
    assert sensor_ids([sensor]) == {sensor["sensor_id"]}
    with pytest.raises(MeasurementError, match="duplicate"):
        sensor_ids([sensor, sensor])
    with pytest.raises(MeasurementError):
        parse_sensor_description("not-json")
    with pytest.raises(MeasurementError, match="boom"):
        parse_sensor_description('{"kind":"error","message":"boom"}')
    with pytest.raises(MeasurementError, match="incomplete"):
        parse_sensor_description('{"kind":"sensor"}')


def test_voltage_protocol_parsing_and_validation() -> None:
    payload = {
        "kind": "voltage",
        "timestamp_ns": 100,
        "wall_time_utc": "2026-07-23T12:00:00+00:00",
        "sequence": 1,
        "update_sequence": 3,
        "voltage_v": 1.225,
        "value_changed": True,
    }
    sample = parse_voltage_reading(
        json.dumps(payload),
        requested_at_ns=90,
        received_at_ns=110,
    )
    assert sample.voltage_v == 1.225
    assert sample.wall_time_utc.tzinfo is not None
    with pytest.raises(MeasurementError):
        parse_voltage_reading(
            "{",
            requested_at_ns=0,
            received_at_ns=0,
        )
    with pytest.raises(MeasurementError, match="helper error"):
        parse_voltage_reading(
            '{"kind":"error"}',
            requested_at_ns=0,
            received_at_ns=0,
        )
    payload["voltage_v"] = 0
    with pytest.raises(MeasurementError, match="invalid voltage"):
        parse_voltage_reading(
            json.dumps(payload),
            requested_at_ns=0,
            received_at_ns=0,
        )
    payload["voltage_v"] = 1.2
    payload["wall_time_utc"] = "2026-07-23T12:00:00"
    with pytest.raises(MeasurementError, match="timezone"):
        parse_voltage_reading(
            json.dumps(payload),
            requested_at_ns=0,
            received_at_ns=0,
        )
