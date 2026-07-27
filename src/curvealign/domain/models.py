"""Immutable CurveAlign domain models."""

from dataclasses import dataclass
from datetime import datetime

from curvealign.domain.enums import MatchStatus


@dataclass(frozen=True)
class CpuInfo:
    """CPU identity and core counts."""

    manufacturer: str
    model: str
    physical_core_count: int
    logical_processor_count: int
    smt_enabled: bool


@dataclass(frozen=True)
class CoreTopology:
    """Mapping from physical cores to logical CPUs used by the CLI."""

    physical_to_logical: dict[int, tuple[int, ...]]

    @property
    def physical_core_ids(self) -> tuple[int, ...]:
        """Return sorted physical core identifiers."""
        return tuple(sorted(self.physical_to_logical))

    def logical_ids_for(self, physical_core_id: int) -> tuple[int, ...]:
        """Return the logical CPUs belonging to a physical core."""
        return self.physical_to_logical[physical_core_id]


@dataclass(frozen=True)
class RankedCore:
    """One physical core's quality rank."""

    physical_core_id: int
    logical_cpu_ids: tuple[int, ...]
    rank: int
    quality_score: float | None
    is_gold_core: bool
    is_silver_core: bool
    source: str


@dataclass(frozen=True)
class VoltageSensor:
    """A voltage sensor exposed by a provider."""

    sensor_id: str
    hardware_name: str
    sensor_name: str
    sensor_type: str
    current_value_v: float | None
    provider: str


@dataclass(frozen=True)
class VoltageSample:
    """A fresh voltage observation with monotonic and wall-clock timestamps."""

    monotonic_ns: int
    wall_time_utc: datetime
    voltage_v: float
    sensor_id: str
    provider: str


@dataclass(frozen=True)
class VoltageStatistics:
    """Statistics for a validated voltage sample window."""

    sample_count: int
    minimum_v: float
    maximum_v: float
    mean_v: float
    median_v: float
    trimmed_mean_v: float
    stddev_v: float
    average_interval_ms: float
    maximum_interval_ms: float


@dataclass(frozen=True)
class CandidateMeasurement:
    """The representative voltage measured for one candidate CO offset."""

    physical_core_id: int
    offset: int
    representative_voltage_v: float
    reference_voltage_v: float
    absolute_error_v: float
    statistics: VoltageStatistics
    captured_at_utc: datetime
    samples: tuple[VoltageSample, ...]


@dataclass(frozen=True)
class CoreAlignmentResult:
    """Final alignment suggestion for one physical core."""

    physical_core_id: int
    logical_cpu_ids: tuple[int, ...]
    quality_rank: int
    is_gold_core: bool
    is_silver_core: bool
    calculated_offset: int
    measured_voltage_v: float
    reference_voltage_v: float
    voltage_delta_v: float
    matched: bool
    status: MatchStatus
    measurements: tuple[CandidateMeasurement, ...]


@dataclass(frozen=True)
class VoltageProfileCoreResult:
    """One core's selected CO for a default or target-voltage profile."""

    physical_core_id: int
    offset: int
    measured_voltage_v: float | None
    target_voltage_v: float
    voltage_delta_v: float | None
    status: MatchStatus
    measurements: tuple[CandidateMeasurement, ...]


@dataclass(frozen=True)
class VoltageProfileResult:
    """A complete per-core CO layout associated with one measured/target voltage."""

    target_voltage_v: float
    is_default_profile: bool
    results: tuple[VoltageProfileCoreResult, ...]
    completed_at_utc: datetime


@dataclass(frozen=True)
class AlignmentSessionResult:
    """Serializable outcome of a complete alignment session."""

    session_id: str
    cpu: CpuInfo
    started_at_utc: datetime
    completed_at_utc: datetime
    reference_core_id: int
    reference_voltage_v: float
    results: tuple[CoreAlignmentResult, ...]
    status: str
    sensor_id: str
    core_ranking: tuple[int, ...]
    restored_to_zero: bool
    original_fmax_mhz: int | None
    test_fmax_mhz: int | None
    restored_fmax: bool
    voltage_profiles: tuple[VoltageProfileResult, ...] = ()
