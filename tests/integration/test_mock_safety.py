import pytest

from curvealign.algorithm.aligner import AlignmentEngine
from curvealign.application.cancellation import CancellationToken
from curvealign.config.schema import AlgorithmSettings
from curvealign.domain.enums import SessionState
from curvealign.domain.errors import (
    BackendError,
    MeasurementError,
    MeasurementUnstableError,
)
from curvealign.domain.models import CoreTopology, CpuInfo
from curvealign.infrastructure.mock import (
    MockCoreRankingProvider,
    MockCurveOptimizerBackend,
    MockVoltageProvider,
    MockWorkloadController,
)


def test_sensor_failure_still_restores_every_core_to_zero() -> None:
    topology = CoreTopology({0: (0, 2), 1: (1, 3)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    voltage.fail_after_samples = 25
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 4, True),
        settle=lambda _seconds: None,
    )

    with pytest.raises(MeasurementError):
        engine.run("mock/core-voltage")

    assert backend.get_offsets() == {0: 0, 1: 0}
    assert not workload.is_running()
    assert engine.state_machine.state is SessionState.FAILED


def test_limit_reached_never_writes_below_user_floor() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -60})
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(minimum_offset=-12),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")
    result = session.results[1]
    assert result.calculated_offset == -12
    assert result.status.value == "limit_reached"
    assert result.matched is False
    assert all(offset >= -12 for write in backend.write_history for offset in write.values())
    assert backend.get_offsets() == {0: 0, 1: 0}


def test_unstable_windows_retry_then_abort_and_restore() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    voltage.noise_pattern_v = (-0.02, 0.02)
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(MeasurementUnstableError):
        engine.run("mock/core-voltage")
    assert backend.get_offsets() == {0: 0, 1: 0}
    assert engine.state_machine.state is SessionState.FAILED


def test_cancel_is_cooperative_and_restores_zero() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    cancellation = CancellationToken()
    cancellation.cancel()
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        cancellation=cancellation,
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")
    assert session.status == "cancelled"
    assert session.restored_to_zero
    assert backend.get_offsets() == {0: 0, 1: 0}
    assert engine.state_machine.state is SessionState.CANCELLED


def test_write_failure_aborts_before_sampling_and_restores_zero() -> None:
    class FailingNonZeroBackend(MockCurveOptimizerBackend):
        def set_offsets(self, offsets: dict[int, int]) -> None:
            if any(offset < 0 for offset in offsets.values()):
                raise BackendError("injected persistent CLI write failure")
            super().set_offsets(offsets)

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = FailingNonZeroBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(BackendError):
        engine.run("mock/core-voltage")
    assert backend.get_offsets() == {0: 0, 1: 0}
    assert engine.state_machine.state is SessionState.FAILED


def test_workload_worker_exit_aborts_and_restores_zero() -> None:
    class ExitingWorkload(MockWorkloadController):
        def start(self, logical_cpu_id: int) -> None:
            super().start(logical_cpu_id)
            self._running = False

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = ExitingWorkload(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(BackendError, match="workload"):
        engine.run("mock/core-voltage")
    assert backend.get_offsets() == {0: 0, 1: 0}
    assert engine.state_machine.state is SessionState.FAILED
