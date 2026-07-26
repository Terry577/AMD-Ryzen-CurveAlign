"""Long-lived Sensor Helper voltage provider used by the product workflow."""

from __future__ import annotations

import queue
import subprocess
import threading
import time
from pathlib import Path

from curvealign.domain.errors import MeasurementError, SensorStaleError
from curvealign.domain.models import VoltageSample, VoltageSensor
from curvealign.infrastructure.processes import hidden_window_subprocess_kwargs
from curvealign.infrastructure.sensors.helper_client import (
    SensorHelperClient,
    parse_voltage_reading,
)


class SensorHelperVoltageProvider:
    """Read fresh voltage samples from one persistent helper stream."""

    def __init__(
        self,
        executable: Path,
        *,
        interval_ms: int = 150,
        stale_after_seconds: float = 3.0,
        maximum_consecutive_failures: int = 3,
    ) -> None:
        if interval_ms < 10:
            raise ValueError("interval_ms must be at least 10")
        if stale_after_seconds <= 0:
            raise ValueError("stale_after_seconds must be positive")
        if maximum_consecutive_failures < 1:
            raise ValueError("maximum_consecutive_failures must be at least one")
        self._client = SensorHelperClient(executable)
        self._executable = executable.expanduser().resolve()
        self._interval_ms = interval_ms
        self._stale_after_seconds = stale_after_seconds
        self._maximum_failures = maximum_consecutive_failures
        self._initialized = False
        self._sensor_id: str | None = None
        self._process: subprocess.Popen[str] | None = None
        self._reader: threading.Thread | None = None
        self._received: queue.Queue[tuple[int, str] | None] = queue.Queue()
        self._consecutive_failures = 0

    def initialize(self) -> None:
        """Mark the provider ready; the stream starts after sensor selection."""
        self._initialized = True

    def enumerate_voltage_sensors(self) -> list[VoltageSensor]:
        """Return the helper's voltage sensors in product-domain form."""
        sensors = self._client.enumerate_sensors()
        return [
            VoltageSensor(
                sensor_id=str(sensor["sensor_id"]),
                hardware_name=str(sensor["hardware_name"]),
                sensor_name=str(sensor["sensor_name"]),
                sensor_type=str(sensor["sensor_type"]),
                current_value_v=(
                    float(sensor["value"]) if sensor.get("value") is not None else None
                ),
                provider="sensor_helper",
            )
            for sensor in sensors
            if str(sensor.get("sensor_type", "")).casefold() == "voltage"
        ]

    def select_sensor(self, sensor_id: str) -> None:
        """Select a sensor and launch its persistent JSON-lines stream."""
        if not self._initialized:
            raise MeasurementError("sensor provider is not initialized")
        if not sensor_id.strip():
            raise MeasurementError("a voltage sensor must be selected")
        self.close_stream()
        self._sensor_id = sensor_id
        command = [
            str(self._executable),
            "stream",
            "--sensor-id",
            sensor_id,
            "--interval-ms",
            str(self._interval_ms),
            "--duration-ms",
            str(24 * 60 * 60 * 1000),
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
            raise MeasurementError(f"could not start Sensor Helper: {exc}") from exc
        if process.stdout is None or process.stderr is None:
            process.kill()
            raise MeasurementError("Sensor Helper pipes were not created")
        self._process = process
        self._received = queue.Queue()

        def read_stdout() -> None:
            assert process.stdout is not None
            for line in process.stdout:
                self._received.put((time.perf_counter_ns(), line))
            self._received.put(None)

        self._reader = threading.Thread(
            target=read_stdout,
            name="CurveAlign-SensorReader",
            daemon=True,
        )
        self._reader.start()

    def read_voltage(self) -> VoltageSample:
        """Wait for one valid fresh voltage sample."""
        if self._process is None or self._sensor_id is None:
            raise MeasurementError("no voltage sensor stream is active")
        while self._consecutive_failures < self._maximum_failures:
            try:
                item = self._received.get(timeout=self._stale_after_seconds)
            except queue.Empty as exc:
                raise SensorStaleError(
                    "no Sensor Helper sample was received for more than "
                    f"{self._stale_after_seconds:g} seconds"
                ) from exc
            if item is None:
                stderr = (
                    self._process.stderr.read().strip() if self._process.stderr is not None else ""
                )
                raise MeasurementError(
                    "Sensor Helper exited unexpectedly" + (f": {stderr}" if stderr else "")
                )
            received_at_ns, line = item
            try:
                parsed = parse_voltage_reading(
                    line,
                    requested_at_ns=received_at_ns,
                    received_at_ns=received_at_ns,
                )
            except MeasurementError:
                self._consecutive_failures += 1
                if self._consecutive_failures >= self._maximum_failures:
                    raise
                continue
            self._consecutive_failures = 0
            return VoltageSample(
                monotonic_ns=parsed.helper_monotonic_ns,
                wall_time_utc=parsed.wall_time_utc,
                voltage_v=parsed.voltage_v,
                sensor_id=self._sensor_id,
                provider="sensor_helper",
            )
        raise MeasurementError("Sensor Helper failed repeatedly")

    def prepare_measurement_window(self) -> int:
        """Drop readings queued before the current CO layout finished settling."""
        discarded = 0
        while True:
            try:
                item = self._received.get_nowait()
            except queue.Empty:
                break
            if item is None:
                self._received.put(None)
                break
            discarded += 1
        return discarded

    def close_stream(self) -> None:
        """Stop the active stream without disabling future initialization."""
        process = self._process
        self._process = None
        if process is not None:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=2.0)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait(timeout=2.0)
        if self._reader is not None:
            self._reader.join(timeout=1.0)
        self._reader = None

    def close(self) -> None:
        """Release the helper process."""
        self.close_stream()
        self._initialized = False
        self._sensor_id = None
