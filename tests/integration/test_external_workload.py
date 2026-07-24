from datetime import UTC, datetime, timedelta

from curvealign.algorithm.aligner import AlignmentEngine
from curvealign.config.schema import AlgorithmSettings
from curvealign.domain.models import CoreTopology, CpuInfo, VoltageSample, VoltageSensor
from curvealign.infrastructure.mock import (
    MockCoreRankingProvider,
    MockCurveOptimizerBackend,
)
from curvealign.infrastructure.workload.controller import ExternalWorkloadController


class ConstantVoltageProvider:
    def __init__(self) -> None:
        self.ready = False
        self.closed = False
        self.sample_index = 0

    def initialize(self) -> None:
        self.ready = True

    def enumerate_voltage_sensors(self) -> list[VoltageSensor]:
        return []

    def select_sensor(self, sensor_id: str) -> None:
        assert sensor_id == "external/vcore"

    def read_voltage(self) -> VoltageSample:
        assert self.ready
        self.sample_index += 1
        return VoltageSample(
            monotonic_ns=1_000_000_000 + self.sample_index * 150_000_000,
            wall_time_utc=datetime(2026, 1, 1, tzinfo=UTC)
            + timedelta(milliseconds=150 * self.sample_index),
            voltage_v=1.2,
            sensor_id="external/vcore",
            provider="constant-test",
        )

    def prepare_measurement_window(self) -> int:
        return 0

    def close(self) -> None:
        self.ready = False
        self.closed = True


def test_external_load_mode_keeps_full_alignment_and_restore_workflow() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = ExternalWorkloadController()
    voltage = ConstantVoltageProvider()
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-5,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
        ),
        settle=lambda _seconds: None,
    )

    session = engine.run("external/vcore")

    assert session.status == "completed"
    assert [result.calculated_offset for result in session.results] == [0, 0]
    assert any(-5 in write.values() for write in backend.write_history)
    assert backend.get_offsets() == {0: 0, 1: 0}
    assert workload.is_running() is False
    assert voltage.closed is True
