"""Validated runtime configuration."""

from pathlib import Path

from pydantic import BaseModel, ConfigDict, Field, model_validator

from curvealign.config.defaults import (
    DEFAULT_LOAD_PERCENT,
    DEFAULT_SEARCH_MINIMUM_OFFSET,
    DEFAULT_VOLTAGE_TOLERANCE_V,
    MAX_CO_OFFSET,
    MAX_CONSECUTIVE_STALE_SAMPLES,
    MAX_CPU_TEMPERATURE_C,
    MAX_SAMPLE_STDDEV_V,
    MEASUREMENT_RETRY_COUNT,
    MIN_CO_OFFSET,
    MIN_VALID_SAMPLES,
    OFFSET_STEP,
    SAMPLE_INTERVAL_SECONDS,
    SAMPLE_WINDOW_SECONDS,
    SETTLE_TIME_SECONDS,
    STALE_AFTER_SECONDS,
    WORKLOAD_PERIOD_SECONDS,
)


class AlgorithmSettings(BaseModel):
    """Voltage-alignment algorithm settings."""

    model_config = ConfigDict(frozen=True)

    minimum_offset: int = Field(
        DEFAULT_SEARCH_MINIMUM_OFFSET,
        ge=MIN_CO_OFFSET,
        le=-1,
    )
    maximum_offset: int = MAX_CO_OFFSET
    offset_step: int = OFFSET_STEP
    voltage_tolerance_v: float = Field(DEFAULT_VOLTAGE_TOLERANCE_V, gt=0.0)
    settle_time_seconds: float = Field(SETTLE_TIME_SECONDS, ge=0.0)
    sample_window_seconds: float = Field(SAMPLE_WINDOW_SECONDS, gt=0.0)
    minimum_valid_samples: int = Field(MIN_VALID_SAMPLES, ge=2)
    maximum_sample_stddev_v: float = Field(MAX_SAMPLE_STDDEV_V, gt=0.0)
    measurement_retry_count: int = Field(MEASUREMENT_RETRY_COUNT, ge=0)
    use_measured_ranking: bool = False
    enable_voltage_limit_test: bool = False

    @model_validator(mode="after")
    def preserve_v01_safety_limits(self) -> "AlgorithmSettings":
        """Allow a negative search floor while keeping the hard ceiling and step."""
        if self.maximum_offset != MAX_CO_OFFSET or self.offset_step != OFFSET_STEP:
            raise ValueError("CurveAlign CO maximum and step cannot be overridden")
        return self


class SamplingSettings(BaseModel):
    """Sensor sampling timing settings."""

    target_interval_seconds: float = Field(SAMPLE_INTERVAL_SECONDS, gt=0.0)
    stale_after_seconds: float = Field(STALE_AFTER_SECONDS, gt=0.0)
    maximum_consecutive_stale_samples: int = Field(MAX_CONSECUTIVE_STALE_SAMPLES, ge=1)


class WorkloadSettings(BaseModel):
    """Light workload settings."""

    load_percent: float = Field(DEFAULT_LOAD_PERCENT, gt=0.0, le=100.0)
    period_seconds: float = Field(WORKLOAD_PERIOD_SECONDS, gt=0.0)


class SafetySettings(BaseModel):
    """Hardware safety policy."""

    maximum_cpu_temperature_c: float = Field(MAX_CPU_TEMPERATURE_C, gt=0.0)
    restore_to_zero_on_exit: bool = True
    verify_every_write: bool = True

    @model_validator(mode="after")
    def require_safety_controls(self) -> "SafetySettings":
        """Prevent ordinary settings from disabling mandatory safety controls."""
        if not self.restore_to_zero_on_exit or not self.verify_every_write:
            raise ValueError("CurveAlign 0.1 requires restoration and write verification")
        return self


class BackendSettings(BaseModel):
    """SMU backend settings."""

    ryzen_smu_cli_path: Path = Path("third_party/ryzen-smu-cli/ryzen-smu-cli.exe")


class SensorSettings(BaseModel):
    """Voltage provider selection."""

    provider: str = "sensor_helper"
    sensor_id: str = ""


class CurveAlignSettings(BaseModel):
    """Complete CurveAlign settings document."""

    algorithm: AlgorithmSettings = AlgorithmSettings()
    sampling: SamplingSettings = SamplingSettings()
    workload: WorkloadSettings = WorkloadSettings()
    safety: SafetySettings = SafetySettings()
    backend: BackendSettings = BackendSettings()
    sensor: SensorSettings = SensorSettings()
