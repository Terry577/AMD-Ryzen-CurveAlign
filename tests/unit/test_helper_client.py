import io
import json
import queue
import subprocess
from pathlib import Path
from unittest.mock import patch

import pytest

from curvealign.domain.errors import MeasurementError, SensorStaleError
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient
from curvealign.infrastructure.sensors.voltage_provider import SensorHelperVoltageProvider


def sensor_line(sensor_id: str = "/cpu/voltage/0") -> str:
    return json.dumps(
        {
            "kind": "sensor",
            "hardware_id": "/cpu/0",
            "hardware_name": "AMD",
            "hardware_type": "Cpu",
            "sensor_id": sensor_id,
            "sensor_name": "CPU Core",
            "sensor_type": "Voltage",
            "update_sequence": 1,
        }
    )


def voltage_line(sequence: int = 1) -> str:
    return json.dumps(
        {
            "kind": "voltage",
            "timestamp_ns": sequence * 150_000_000,
            "wall_time_utc": f"2026-07-23T12:00:0{sequence}+00:00",
            "sequence": sequence,
            "update_sequence": sequence + 5,
            "voltage_v": 1.2 + sequence * 0.001,
            "value_changed": True,
        }
    )


def helper_path(tmp_path: Path) -> Path:
    path = tmp_path / "CurveAlign.SensorHelper.exe"
    path.write_bytes(b"placeholder")
    return path


def test_enumerate_sensors_uses_read_only_command(tmp_path) -> None:
    completed = subprocess.CompletedProcess(
        args=[],
        returncode=0,
        stdout=sensor_line() + "\n",
        stderr="",
    )
    with patch("subprocess.run", return_value=completed) as run:
        sensors = SensorHelperClient(helper_path(tmp_path)).enumerate_sensors()
    assert sensors[0]["sensor_name"] == "CPU Core"
    assert run.call_args.args[0][1] == "enumerate"
    assert run.call_args.kwargs["shell"] is False
    assert "creationflags" in run.call_args.kwargs


def test_enumeration_failure_and_constructor_validation(tmp_path) -> None:
    with pytest.raises(MeasurementError, match="not found"):
        SensorHelperClient(tmp_path / "missing.exe")
    with pytest.raises(ValueError):
        SensorHelperClient(helper_path(tmp_path), command_timeout_seconds=0)
    with patch("subprocess.run", side_effect=OSError("boom")):
        with pytest.raises(MeasurementError, match="enumeration failed"):
            SensorHelperClient(helper_path(tmp_path)).enumerate_sensors()


class FakeProcess:
    def __init__(self, lines: list[str], return_code: int = 0) -> None:
        self.stdout = io.StringIO("\n".join(lines) + "\n")
        self.stderr = io.StringIO("helper crashed" if return_code else "")
        self._return_code = return_code
        self.killed = False

    def wait(self, timeout=None):
        return self._return_code

    def poll(self):
        return self._return_code

    def kill(self):
        self.killed = True
        self._return_code = -9


def test_stream_captures_json_lines(tmp_path) -> None:
    fake = FakeProcess([voltage_line(1), voltage_line(2), voltage_line(3)])
    with patch("subprocess.Popen", return_value=fake) as popen:
        samples = SensorHelperClient(helper_path(tmp_path)).stream(
            "/cpu/voltage/0",
            duration_seconds=0.1,
            interval_ms=150,
        )
    assert [sample.sequence for sample in samples] == [1, 2, 3]
    command = popen.call_args.args[0]
    assert command[1] == "stream"
    assert "--duration-ms" in command
    assert "creationflags" in popen.call_args.kwargs


def test_product_voltage_stream_uses_hidden_window_flags(tmp_path) -> None:
    fake = FakeProcess([voltage_line()])
    provider = SensorHelperVoltageProvider(helper_path(tmp_path))
    provider.initialize()

    with patch("subprocess.Popen", return_value=fake) as popen:
        provider.select_sensor("/cpu/voltage/0")
        provider.close()

    assert "creationflags" in popen.call_args.kwargs


def test_helper_crash_and_stream_argument_validation(tmp_path) -> None:
    client = SensorHelperClient(helper_path(tmp_path))
    with patch("subprocess.Popen", return_value=FakeProcess([voltage_line()], 7)):
        with pytest.raises(MeasurementError, match="exited with code 7"):
            client.stream("id", duration_seconds=0.1, interval_ms=150)
    with pytest.raises(ValueError):
        client.stream("id", duration_seconds=0, interval_ms=150)
    with pytest.raises(ValueError):
        client.stream("id", duration_seconds=1, interval_ms=1)
    with patch("subprocess.Popen", side_effect=OSError("start failed")):
        with pytest.raises(MeasurementError, match="could not start"):
            client.stream("id", duration_seconds=0.1, interval_ms=150)


def test_measurement_window_discards_queued_pre_settle_samples(tmp_path) -> None:
    provider = SensorHelperVoltageProvider(helper_path(tmp_path))
    provider._received.put((1, voltage_line(1)))
    provider._received.put((2, voltage_line(2)))

    assert provider.prepare_measurement_window() == 2
    assert provider._received.empty()

    provider._received.put(None)
    assert provider.prepare_measurement_window() == 0
    assert provider._received.get_nowait() is None


def test_voltage_provider_allows_three_seconds_for_scheduler_jitter(tmp_path) -> None:
    provider = SensorHelperVoltageProvider(helper_path(tmp_path))
    provider._process = FakeProcess([])
    provider._sensor_id = "/cpu/voltage/0"

    with (
        patch.object(provider._received, "get", side_effect=queue.Empty) as receive,
        pytest.raises(SensorStaleError, match="more than 3 seconds"),
    ):
        provider.read_voltage()

    receive.assert_called_once_with(timeout=3.0)
