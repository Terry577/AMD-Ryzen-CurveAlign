"""Deterministic hardware-free adapters used for development and tests."""

from datetime import UTC, datetime, timedelta

from curvealign.algorithm.limits import (
    validate_co_offset,
    validate_fmax_mhz,
    validate_offsets,
)
from curvealign.domain.errors import BackendError, MeasurementError
from curvealign.domain.models import (
    CoreTopology,
    RankedCore,
    VoltageSample,
    VoltageSensor,
)


class MockCurveOptimizerBackend:
    """In-memory CO backend with the same validation contract as hardware."""

    def __init__(self, topology: CoreTopology, *, initial_fmax_mhz: int = 5225) -> None:
        self._topology = topology
        self._offsets = dict.fromkeys(topology.physical_core_ids, 0)
        self._fmax_mhz = validate_fmax_mhz(initial_fmax_mhz)
        self.write_history: list[dict[int, int]] = []
        self.fmax_write_history: list[int] = []
        self.fail_on_write_number: int | None = None
        self.fail_on_fmax_write_number: int | None = None
        self._write_count = 0
        self._fmax_write_count = 0

    def get_offsets(self) -> dict[int, int]:
        """Return a copy of current physical-core offsets."""
        return dict(self._offsets)

    def set_offsets(self, offsets: dict[int, int]) -> None:
        """Validate and apply a complete or partial mapping."""
        validated = validate_offsets(offsets)
        unknown = set(validated) - set(self._topology.physical_core_ids)
        if unknown:
            raise BackendError(f"unknown physical core ids: {sorted(unknown)}")
        self._write_count += 1
        if self.fail_on_write_number == self._write_count:
            raise BackendError("injected mock write failure")
        self._offsets.update(validated)
        self.write_history.append(dict(self._offsets))

    def set_all_offsets(self, offset: int) -> None:
        """Apply one validated offset to every core."""
        value = validate_co_offset(offset)
        self.set_offsets(dict.fromkeys(self._topology.physical_core_ids, value))

    def verify_offsets(self, expected: dict[int, int]) -> None:
        """Raise if any expected read-back value differs."""
        validated = validate_offsets(expected)
        mismatches = {
            core_id: (offset, self._offsets.get(core_id))
            for core_id, offset in validated.items()
            if self._offsets.get(core_id) != offset
        }
        if mismatches:
            raise BackendError(f"mock offset verification failed: {mismatches}")

    def get_enabled_core_mapping(self) -> CoreTopology:
        """Return the configured physical/logical topology."""
        return self._topology

    def get_fmax(self) -> int:
        """Return the simulated all-core maximum-frequency limit."""
        return self._fmax_mhz

    def set_fmax(self, megahertz: int) -> None:
        """Validate and apply a simulated FMax limit."""
        value = validate_fmax_mhz(megahertz)
        self._fmax_write_count += 1
        if self.fail_on_fmax_write_number == self._fmax_write_count:
            raise BackendError("injected mock FMax write failure")
        self._fmax_mhz = value
        self.fmax_write_history.append(value)


class MockWorkloadController:
    """A no-process workload adapter that records the selected logical CPU."""

    def __init__(self, topology: CoreTopology) -> None:
        self._logical_to_physical = {
            logical_id: physical_id
            for physical_id, logical_ids in topology.physical_to_logical.items()
            for logical_id in logical_ids
        }
        self.current_physical_core_id: int | None = None
        self.current_logical_cpu_id: int | None = None
        self._running = False

    def start(self, logical_cpu_id: int) -> None:
        """Start or retarget the mock workload."""
        try:
            physical_id = self._logical_to_physical[logical_cpu_id]
        except KeyError as exc:
            raise ValueError(f"unknown logical CPU {logical_cpu_id}") from exc
        self.current_logical_cpu_id = logical_cpu_id
        self.current_physical_core_id = physical_id
        self._running = True

    def stop(self) -> None:
        """Stop the mock workload."""
        self._running = False
        self.current_logical_cpu_id = None
        self.current_physical_core_id = None

    def is_running(self) -> bool:
        """Return current mock workload health."""
        return self._running


class MockCoreRankingProvider:
    """Return a manually supplied, fully validated core ranking."""

    def __init__(self, topology: CoreTopology, ranked_core_ids: list[int]) -> None:
        expected = set(topology.physical_core_ids)
        if len(ranked_core_ids) != len(expected) or set(ranked_core_ids) != expected:
            raise ValueError("ranking must contain every physical core exactly once")
        self._ranking = [
            RankedCore(
                physical_core_id=core_id,
                logical_cpu_ids=topology.logical_ids_for(core_id),
                rank=index,
                quality_score=None,
                is_gold_core=index == 1,
                is_silver_core=index == 2,
                source="mock-manual",
            )
            for index, core_id in enumerate(ranked_core_ids, start=1)
        ]

    def get_ranked_physical_cores(self) -> list[RankedCore]:
        """Return best-to-worst cores."""
        return list(self._ranking)


class MockVoltageProvider:
    """Generate deterministic fresh voltage samples from the active mock CO."""

    def __init__(
        self,
        backend: MockCurveOptimizerBackend,
        workload: MockWorkloadController,
        target_offsets: dict[int, int],
        *,
        reference_voltage_v: float = 1.225,
        volts_per_step: float = 0.004,
        interval_seconds: float = 0.150,
    ) -> None:
        self._backend = backend
        self._workload = workload
        if not target_offsets or any(
            isinstance(offset, bool) or not isinstance(offset, int) or offset > 0
            for offset in target_offsets.values()
        ):
            raise ValueError("mock voltage targets must be non-positive integers")
        self._target_offsets = dict(target_offsets)
        self._reference_voltage_v = reference_voltage_v
        self._volts_per_step = volts_per_step
        self._interval_ns = int(interval_seconds * 1_000_000_000)
        self._initialized = False
        self._selected = False
        self._sample_index = 0
        self._monotonic_ns = 1_000_000_000
        self._wall_time = datetime(2026, 1, 1, tzinfo=UTC)
        self.fail_after_samples: int | None = None
        self.noise_pattern_v = (0.0, 0.0002, -0.0002, 0.0001, -0.0001)

    def initialize(self) -> None:
        """Initialize the deterministic provider."""
        self._initialized = True

    def enumerate_voltage_sensors(self) -> list[VoltageSensor]:
        """Return the one synthetic sensor."""
        return [
            VoltageSensor(
                sensor_id="mock/core-voltage",
                hardware_name="Mock AMD CPU",
                sensor_name="Mock Core Voltage",
                sensor_type="Voltage",
                current_value_v=self._reference_voltage_v,
                provider="mock",
            )
        ]

    def select_sensor(self, sensor_id: str) -> None:
        """Select the synthetic sensor."""
        if sensor_id != "mock/core-voltage":
            raise MeasurementError(f"unknown mock sensor {sensor_id!r}")
        self._selected = True

    def read_voltage(self) -> VoltageSample:
        """Return a fresh synthetic voltage observation."""
        if not self._initialized or not self._selected:
            raise MeasurementError("mock voltage provider is not ready")
        if not self._workload.is_running() or self._workload.current_physical_core_id is None:
            raise MeasurementError("mock workload is not running")
        if self.fail_after_samples is not None and self._sample_index >= self.fail_after_samples:
            raise MeasurementError("injected mock sensor failure")

        core_id = self._workload.current_physical_core_id
        offset = self._backend.get_offsets()[core_id]
        target = self._target_offsets[core_id]
        noise = self.noise_pattern_v[self._sample_index % len(self.noise_pattern_v)]
        voltage = self._reference_voltage_v + self._volts_per_step * (offset - target) + noise
        self._sample_index += 1
        self._monotonic_ns += self._interval_ns
        self._wall_time += timedelta(seconds=self._interval_ns / 1_000_000_000)
        return VoltageSample(
            monotonic_ns=self._monotonic_ns,
            wall_time_utc=self._wall_time,
            voltage_v=voltage,
            sensor_id="mock/core-voltage",
            provider="mock",
        )

    def prepare_measurement_window(self) -> int:
        """The deterministic provider never buffers samples."""
        return 0

    def close(self) -> None:
        """Close the provider."""
        self._initialized = False
        self._selected = False
