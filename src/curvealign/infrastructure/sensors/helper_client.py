"""Read-only JSON Lines client for CurveAlign.SensorHelper."""

from __future__ import annotations

import json
import math
import queue
import subprocess
import threading
import time
from collections.abc import Sequence
from datetime import datetime
from pathlib import Path
from typing import Any

from curvealign.diagnostics.models import SensorBenchmarkSample
from curvealign.domain.errors import MeasurementError
from curvealign.infrastructure.processes import hidden_window_subprocess_kwargs


def parse_sensor_description(line: str) -> dict[str, Any]:
    """Parse and minimally validate one helper sensor-enumeration line."""
    try:
        payload: dict[str, Any] = json.loads(line)
    except json.JSONDecodeError as exc:
        raise MeasurementError("sensor helper emitted invalid JSON") from exc
    if payload.get("kind") == "error":
        raise MeasurementError(str(payload.get("message", "sensor helper error")))
    required = {
        "hardware_id",
        "hardware_name",
        "hardware_type",
        "sensor_id",
        "sensor_name",
        "sensor_type",
        "update_sequence",
    }
    if payload.get("kind") != "sensor" or not required.issubset(payload):
        raise MeasurementError("sensor helper emitted an incomplete sensor description")
    return payload


def parse_voltage_reading(
    line: str,
    *,
    requested_at_ns: int,
    received_at_ns: int,
) -> SensorBenchmarkSample:
    """Parse one voltage JSON object and attach Python-side timing."""
    try:
        payload: dict[str, Any] = json.loads(line)
    except json.JSONDecodeError as exc:
        raise MeasurementError("sensor helper emitted invalid voltage JSON") from exc
    if payload.get("kind") == "error":
        raise MeasurementError(str(payload.get("message", "sensor helper error")))
    required = {
        "timestamp_ns",
        "wall_time_utc",
        "sequence",
        "update_sequence",
        "voltage_v",
        "value_changed",
    }
    if payload.get("kind") != "voltage" or not required.issubset(payload):
        raise MeasurementError("sensor helper emitted an incomplete voltage reading")
    voltage = float(payload["voltage_v"])
    if not math.isfinite(voltage) or voltage <= 0:
        raise MeasurementError("sensor helper emitted an invalid voltage")
    try:
        wall_time = datetime.fromisoformat(str(payload["wall_time_utc"]).replace("Z", "+00:00"))
    except ValueError as exc:
        raise MeasurementError("sensor helper emitted an invalid wall timestamp") from exc
    if wall_time.tzinfo is None:
        raise MeasurementError("sensor helper wall timestamp must include a timezone")
    return SensorBenchmarkSample(
        requested_at_ns=requested_at_ns,
        received_at_ns=received_at_ns,
        helper_monotonic_ns=int(payload["timestamp_ns"]),
        wall_time_utc=wall_time,
        sequence=int(payload["sequence"]),
        update_sequence=int(payload["update_sequence"]),
        voltage_v=voltage,
        changed=bool(payload["value_changed"]),
    )


class SensorHelperClient:
    """Launch only the helper's read-only enumerate and stream commands."""

    def __init__(self, executable: Path, *, command_timeout_seconds: float = 10.0) -> None:
        self._executable = executable.expanduser().resolve()
        if not self._executable.is_file():
            raise MeasurementError(f"sensor helper not found: {self._executable}")
        if command_timeout_seconds <= 0:
            raise ValueError("command_timeout_seconds must be positive")
        self._timeout = command_timeout_seconds

    def enumerate_sensors(self) -> list[dict[str, Any]]:
        """Return every voltage sensor emitted by the helper."""
        try:
            completed = subprocess.run(
                [str(self._executable), "enumerate"],
                check=True,
                capture_output=True,
                text=True,
                timeout=self._timeout,
                shell=False,
                **hidden_window_subprocess_kwargs(),
            )
        except (OSError, subprocess.SubprocessError) as exc:
            raise MeasurementError(f"sensor helper enumeration failed: {exc}") from exc
        return [
            parse_sensor_description(line) for line in completed.stdout.splitlines() if line.strip()
        ]

    def stream(
        self,
        sensor_id: str,
        *,
        duration_seconds: float,
        interval_ms: int,
    ) -> list[SensorBenchmarkSample]:
        """Capture timestamped helper readings in real time."""
        if duration_seconds <= 0:
            raise ValueError("duration_seconds must be positive")
        if interval_ms < 10:
            raise ValueError("interval_ms must be at least 10")
        duration_ms = math.ceil(duration_seconds * 1000)
        command = [
            str(self._executable),
            "stream",
            "--sensor-id",
            sensor_id,
            "--interval-ms",
            str(interval_ms),
            "--duration-ms",
            str(duration_ms),
        ]
        try:
            process = subprocess.Popen(
                command,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                bufsize=1,
                shell=False,
                **hidden_window_subprocess_kwargs(),
            )
        except OSError as exc:
            raise MeasurementError(f"could not start sensor helper: {exc}") from exc
        if process.stdout is None or process.stderr is None:
            process.kill()
            raise MeasurementError("sensor helper pipes were not created")

        received_lines: queue.Queue[tuple[int, str] | None] = queue.Queue()

        def read_stdout() -> None:
            assert process.stdout is not None
            for line in process.stdout:
                received_lines.put((time.perf_counter_ns(), line))
            received_lines.put(None)

        reader = threading.Thread(target=read_stdout, name="sensor-helper-reader", daemon=True)
        reader.start()
        started_ns = time.perf_counter_ns()
        deadline = time.monotonic() + duration_seconds + self._timeout
        samples: list[SensorBenchmarkSample] = []
        try:
            while True:
                remaining = deadline - time.monotonic()
                if remaining <= 0:
                    raise MeasurementError("sensor helper stream timed out")
                try:
                    item = received_lines.get(timeout=remaining)
                except queue.Empty as exc:
                    raise MeasurementError("sensor helper stream timed out") from exc
                if item is None:
                    break
                received_at_ns, line = item
                if not line.strip():
                    continue
                requested_at_ns = started_ns + len(samples) * interval_ms * 1_000_000
                samples.append(
                    parse_voltage_reading(
                        line,
                        requested_at_ns=requested_at_ns,
                        received_at_ns=received_at_ns,
                    )
                )
            return_code = process.wait(timeout=self._timeout)
            stderr = process.stderr.read().strip()
            if return_code != 0:
                raise MeasurementError(f"sensor helper exited with code {return_code}: {stderr}")
        finally:
            if process.poll() is None:
                process.kill()
                process.wait()
            reader.join(timeout=1.0)
        if not samples:
            raise MeasurementError("sensor helper returned no samples")
        return samples


def sensor_ids(sensors: Sequence[dict[str, Any]]) -> set[str]:
    """Return unique sensor identifiers, rejecting duplicate helper output."""
    identifiers = [str(sensor["sensor_id"]) for sensor in sensors]
    if len(identifiers) != len(set(identifiers)):
        raise MeasurementError("sensor helper returned duplicate sensor identifiers")
    return set(identifiers)
