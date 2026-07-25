"""Simple persisted product settings for the v0.1 desktop UI."""

from pydantic import BaseModel, ConfigDict, Field, field_validator

from curvealign.config.defaults import (
    DEFAULT_SEARCH_MINIMUM_OFFSET,
    MIN_CO_OFFSET,
)


class ProductSettings(BaseModel):
    """User-editable desktop settings; hardware confirmation text is never stored."""

    model_config = ConfigDict(extra="ignore")

    smu_cli_path: str = ""
    sensor_helper_path: str = ""
    selected_sensor_id: str = ""
    selected_hardware_id: str = ""
    selected_sensor_name: str = ""
    core_ranking: list[int] = Field(default_factory=lambda: [3, 1, 2, 4, 5, 0, 7, 6])
    sample_interval_ms: int = Field(150, ge=10, le=5000)
    settle_time_seconds: float = Field(1.5, ge=0.0, le=60.0)
    sample_window_seconds: float = Field(3.0, gt=0.0, le=120.0)
    voltage_tolerance_v: float = Field(0.003, gt=0.0, le=0.100)
    per_logical_load_percent: float = Field(5.0, gt=0.0, le=100.0)
    use_internal_workload: bool = True
    use_measured_ranking: bool = False
    enable_voltage_limit_test: bool = False
    minimum_co_offset: int = Field(
        DEFAULT_SEARCH_MINIMUM_OFFSET,
        ge=MIN_CO_OFFSET,
        le=-1,
    )
    hardware_mode_enabled: bool = False

    @field_validator("core_ranking")
    @classmethod
    def ranking_has_unique_non_negative_cores(cls, value: list[int]) -> list[int]:
        if not value or len(value) != len(set(value)) or any(item < 0 for item in value):
            raise ValueError("core ranking must contain unique non-negative core IDs")
        return value
