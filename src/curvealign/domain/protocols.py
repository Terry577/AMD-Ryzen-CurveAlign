"""Ports used by the domain and application layers."""

from typing import Protocol

from curvealign.domain.models import (
    CoreTopology,
    RankedCore,
    VoltageSample,
    VoltageSensor,
)


class CurveOptimizerBackend(Protocol):
    """Read, write, and verify per-core Curve Optimizer offsets."""

    def get_offsets(self) -> dict[int, int]:
        """Return offsets keyed by physical core identifier."""
        ...

    def set_offsets(self, offsets: dict[int, int]) -> None:
        """Apply offsets after validating every signed value."""
        ...

    def set_all_offsets(self, offset: int) -> None:
        """Apply one offset to every physical core."""
        ...

    def verify_offsets(self, expected: dict[int, int]) -> None:
        """Raise when read-back values differ from expected values."""
        ...

    def get_enabled_core_mapping(self) -> CoreTopology:
        """Return the physical/logical CPU mapping."""
        ...


class FrequencyLimitBackend(Protocol):
    """Read and write the all-core maximum boost-frequency limit."""

    def get_fmax(self) -> int:
        """Return the current FMax limit in MHz."""
        ...

    def set_fmax(self, megahertz: int) -> None:
        """Apply one validated FMax limit in MHz."""
        ...


class VoltageProvider(Protocol):
    """Provide fresh voltage observations."""

    def initialize(self) -> None:
        """Initialize the provider."""
        ...

    def enumerate_voltage_sensors(self) -> list[VoltageSensor]:
        """Return available voltage sensors."""
        ...

    def select_sensor(self, sensor_id: str) -> None:
        """Select one sensor for reads."""
        ...

    def read_voltage(self) -> VoltageSample:
        """Return one fresh voltage sample."""
        ...

    def prepare_measurement_window(self) -> int:
        """Discard samples captured before the next post-settle window."""
        ...

    def close(self) -> None:
        """Release provider resources."""
        ...


class CoreRankingProvider(Protocol):
    """Provide verified physical-core quality order."""

    def get_ranked_physical_cores(self) -> list[RankedCore]:
        """Return every physical core in best-to-worst order."""
        ...


class WorkloadController(Protocol):
    """Run a persistent all-logical-processor workload."""

    def start(self, logical_cpu_id: int) -> None:
        """Start or retarget the workload."""
        ...

    def stop(self) -> None:
        """Stop the workload gracefully."""
        ...

    def is_running(self) -> bool:
        """Return whether the workload process is healthy."""
        ...
