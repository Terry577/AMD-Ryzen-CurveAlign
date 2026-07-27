import csv
import json
from dataclasses import replace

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
from curvealign.domain.models import CoreTopology, CpuInfo, VoltageSample
from curvealign.infrastructure.mock import (
    MockCoreRankingProvider,
    MockCurveOptimizerBackend,
    MockVoltageProvider,
    MockWorkloadController,
)
from curvealign.infrastructure.persistence.result_store import write_report_bundle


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


def test_lower_silver_baseline_becomes_reference_and_gold_is_aligned() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: -10, 1: 0})
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(minimum_offset=-15),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")
    by_core = {result.physical_core_id: result for result in session.results}

    assert session.reference_core_id == 1
    assert session.reference_voltage_v == pytest.approx(1.225, abs=0.0001)
    assert by_core[0].calculated_offset == -10
    assert by_core[0].is_gold_core is True
    assert by_core[1].calculated_offset == 0
    assert by_core[1].is_silver_core is True
    assert len(by_core[1].measurements[0].samples) >= 2 * 8
    assert backend.get_offsets() == {0: 0, 1: 0}


def test_baseline_difference_within_tolerance_preserves_ranked_reference() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(
        backend,
        workload,
        {0: -2, 1: 0},
        volts_per_step=0.001,
    )
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(minimum_offset=-5, voltage_tolerance_v=0.003),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")

    assert session.reference_core_id == 0
    assert [result.calculated_offset for result in session.results] == [0, 0]
    assert backend.get_offsets() == {0: 0, 1: 0}


def test_fresh_zero_below_reference_never_searches_more_negative() -> None:
    class DroppingVoltageProvider(MockVoltageProvider):
        def __init__(
            self,
            backend: MockCurveOptimizerBackend,
            workload: MockWorkloadController,
        ) -> None:
            super().__init__(backend, workload, {0: 0, 1: -3})
            self._test_workload = workload
            self._per_core_samples = {0: 0, 1: 0}

        def read_voltage(self) -> VoltageSample:
            sample = super().read_voltage()
            core_id = self._test_workload.current_physical_core_id
            assert core_id is not None
            self._per_core_samples[core_id] += 1
            if core_id == 1 and self._per_core_samples[core_id] > 4:
                return replace(sample, voltage_v=sample.voltage_v - 0.024)
            return sample

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = DroppingVoltageProvider(backend, workload)
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-10,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
        ),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")
    result = session.results[1]

    assert result.calculated_offset == 0
    assert result.status.value == "measurement_unstable"
    assert [measurement.offset for measurement in result.measurements] == [0]
    assert backend.get_offsets() == {0: 0, 1: 0}


def test_double_window_reference_is_locked_for_every_core() -> None:
    topology = CoreTopology({0: (0,), 1: (1,), 2: (2,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -10, 2: -15})
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1, 2]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 3, 3, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-20,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
        ),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
    )

    session = engine.run("mock/core-voltage")

    assert [result.calculated_offset for result in session.results] == [0, -10, -15]
    assert all(
        result.reference_voltage_v == session.reference_voltage_v for result in session.results
    )
    assert not any(event == "reference_refreshed" for event, _payload in events)
    reference_result = next(
        result for result in session.results if result.physical_core_id == session.reference_core_id
    )
    assert reference_result.measurements[0].statistics.sample_count == 4
    assert all(
        measurement.statistics.sample_count == 2
        for result in session.results
        if result.physical_core_id != session.reference_core_id
        for measurement in result.measurements
    )
    verified_layouts = [
        payload["offsets"] for event, payload in events if event == "layout_verified"
    ]
    assert {0: -20, 1: -10, 2: -20} in verified_layouts
    assert {0: -20, 1: -20, 2: -15} in verified_layouts
    assert backend.get_offsets() == {0: 0, 1: 0, 2: 0}


def test_voltage_limit_test_remeasures_default_layout_and_builds_first_target(
    tmp_path,
) -> None:
    class DefaultLayoutShiftVoltageProvider(MockVoltageProvider):
        def read_voltage(self) -> VoltageSample:
            sample = super().read_voltage()
            if backend.get_offsets() == {0: 0, 1: -5}:
                return replace(sample, voltage_v=sample.voltage_v - 0.007)
            return sample

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = DefaultLayoutShiftVoltageProvider(backend, workload, {0: 0, 1: -5})
    decisions: list[tuple[float, float]] = []
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-25,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
            enable_voltage_limit_test=True,
        ),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
        target_decision_callback=lambda completed, following: (
            decisions.append((completed, following)) or False
        ),
    )

    session = engine.run("mock/core-voltage")

    assert [result.calculated_offset for result in session.results] == [0, -5]
    assert len(session.voltage_profiles) == 2
    default_profile, target_profile = session.voltage_profiles
    assert default_profile.is_default_profile
    assert session.reference_voltage_v == pytest.approx(1.225, abs=0.0001)
    assert default_profile.target_voltage_v == pytest.approx(1.218, abs=0.0001)
    assert [result.offset for result in default_profile.results] == [0, -5]
    assert not target_profile.is_default_profile
    assert target_profile.target_voltage_v == 1.20
    assert [result.offset for result in target_profile.results] == [-6, -11]
    assert all(
        measurement.reference_voltage_v == 1.20
        for result in target_profile.results
        for measurement in result.measurements
    )
    assert decisions == [(1.20, 1.18)]

    verified_layouts = [
        payload["offsets"] for event, payload in events if event == "layout_verified"
    ]
    assert {0: 0, 1: -5} in verified_layouts
    assert {0: -1, 1: -25} in verified_layouts
    assert {0: -25, 1: -6} in verified_layouts
    target_started_at = next(
        index
        for index, (event, _payload) in enumerate(events)
        if event == "voltage_profile_started"
    )
    target_completed_at = next(
        index
        for index, (event, _payload) in enumerate(events[target_started_at:], target_started_at)
        if event == "voltage_profile_completed"
    )
    target_layouts = [
        payload["offsets"]
        for event, payload in events[target_started_at:target_completed_at]
        if event == "layout_verified"
    ]
    assert all(sum(offset != -25 for offset in layout.values()) <= 1 for layout in target_layouts)
    assert all(offset >= -25 for write in backend.write_history for offset in write.values())
    assert backend.get_offsets() == {0: 0, 1: 0}

    paths = write_report_bundle(session, tmp_path)
    report = json.loads(paths["json"].read_text(encoding="utf-8"))
    assert [profile["target_voltage_v"] for profile in report["voltage_profiles"]] == [
        pytest.approx(1.218, abs=0.0001),
        1.20,
    ]
    with paths["voltage_profiles_csv"].open(newline="", encoding="utf-8") as handle:
        rows = list(csv.DictReader(handle))
    assert len(rows) == 4
    assert [row["is_default_profile"] for row in rows] == [
        "true",
        "true",
        "false",
        "false",
    ]


def test_target_profile_inherits_previous_rank_and_falls_back_on_overshoot() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: -10, 1: 0})
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-25,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
            enable_voltage_limit_test=True,
        ),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
        target_decision_callback=lambda _completed, _following: False,
    )

    session = engine.run("mock/core-voltage")

    assert [result.calculated_offset for result in session.results] == [-10, 0]
    target_profile = session.voltage_profiles[1]
    assert target_profile.target_voltage_v == 1.20
    assert [result.offset for result in target_profile.results] == [-16, -6]
    assert [measurement.offset for measurement in target_profile.results[0].measurements] == [
        -11,
        -12,
        -13,
        -14,
        -15,
        -16,
    ]
    assert [measurement.offset for measurement in target_profile.results[1].measurements] == [
        -16,
        0,
        -1,
        -2,
        -3,
        -4,
        -5,
        -6,
    ]
    rejected = [payload for event, payload in events if event == "profile_inherited_start_rejected"]
    assert rejected == [
        {
            "core_id": 1,
            "inherited_offset": -16,
            "fallback_offset": 0,
            "measured_voltage_v": pytest.approx(1.161, abs=0.0001),
            "target_voltage_v": 1.20,
        }
    ]
    assert backend.get_offsets() == {0: 0, 1: 0}


def test_measured_ranking_reorders_cores_and_inherits_previous_result_offset() -> None:
    topology = CoreTopology({0: (0,), 1: (1,), 2: (2,), 3: (3,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: -10, 1: 0, 2: -5, 3: -15})
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [3, 0, 2, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 4, 4, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-20,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
            use_measured_ranking=True,
        ),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
    )

    session = engine.run("mock/core-voltage")

    assert session.core_ranking == (1, 2, 0, 3)
    assert [result.calculated_offset for result in session.results] == [0, -5, -10, -15]
    assert [result.quality_rank for result in session.results] == [1, 2, 3, 4]
    assert [result.measurements[0].offset for result in session.results[1:]] == [0, -5, -10]
    assert sum(len(result.measurements) for result in session.results[1:]) == 18
    ranking_events = [payload["ranking"] for event, payload in events if event == "ranking_updated"]
    assert ranking_events == [[1, 2, 0, 3]]
    assert backend.get_offsets() == {0: 0, 1: 0, 2: 0, 3: 0}


def test_inherited_start_walks_toward_zero_when_it_is_already_too_negative() -> None:
    class DifferentSlopesVoltageProvider(MockVoltageProvider):
        def read_voltage(self) -> VoltageSample:
            sample = super().read_voltage()
            core_id = workload.current_physical_core_id
            assert core_id is not None
            offset = backend.get_offsets()[core_id]
            baseline_add = {0: 0.0, 1: 0.020, 2: 0.025}[core_id]
            slope = {0: 0.004, 1: 0.004, 2: 0.010}[core_id]
            return replace(
                sample,
                voltage_v=sample.voltage_v + baseline_add + (slope - 0.004) * offset,
            )

    topology = CoreTopology({0: (0,), 1: (1,), 2: (2,)})
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = DifferentSlopesVoltageProvider(backend, workload, {0: 0, 1: 0, 2: 0})
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1, 2]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 3, 3, False),
        algorithm=AlgorithmSettings(
            minimum_offset=-10,
            settle_time_seconds=0,
            sample_window_seconds=0.1,
            minimum_valid_samples=2,
            use_measured_ranking=True,
        ),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
    )

    session = engine.run("mock/core-voltage")
    third = session.results[2]

    assert session.core_ranking == (0, 1, 2)
    assert session.results[1].calculated_offset == -5
    assert [measurement.offset for measurement in third.measurements] == [-5, -4, -3, -2]
    assert third.calculated_offset == -3
    reversed_events = [payload for event, payload in events if event == "inherited_start_reversed"]
    assert reversed_events == [
        {
            "core_id": 2,
            "inherited_offset": -5,
            "measured_voltage_v": pytest.approx(1.2, abs=0.0001),
            "reference_voltage_v": pytest.approx(1.225, abs=0.0001),
        }
    ]
    assert not any(measurement.offset == 0 for measurement in third.measurements)
    assert backend.get_offsets() == {0: 0, 1: 0, 2: 0}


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


def test_completed_session_applies_and_restores_saved_fmax() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology, initial_fmax_mhz=5225)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    events: list[tuple[str, dict[str, object]]] = []
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5250,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
        event_callback=lambda event, payload: events.append((event, payload)),
    )

    session = engine.run("mock/core-voltage")

    assert session.original_fmax_mhz == 5225
    assert session.test_fmax_mhz == 5250
    assert session.restored_fmax
    assert backend.fmax_write_history == [5250, 5225]
    assert backend.get_fmax() == 5225
    assert [event for event, _payload in events if event.startswith("fmax_")] == [
        "fmax_saved",
        "fmax_applied",
        "fmax_restore_started",
        "fmax_restore_completed",
    ]


def test_unchanged_fmax_is_verified_without_an_unnecessary_write() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology, initial_fmax_mhz=5225)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5225,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")

    assert session.restored_fmax
    assert backend.fmax_write_history == []
    assert backend.get_fmax() == 5225


def test_unchanged_target_is_restored_if_fmax_drifts_during_the_session() -> None:
    class DriftingFmaxBackend(MockCurveOptimizerBackend):
        def __init__(self, topology: CoreTopology) -> None:
            super().__init__(topology, initial_fmax_mhz=5225)
            self._fmax_reads = 0

        def get_fmax(self) -> int:
            self._fmax_reads += 1
            if self._fmax_reads == 2:
                self._fmax_mhz = 5250
            return super().get_fmax()

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = DriftingFmaxBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5225,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")

    assert session.restored_fmax
    assert backend.fmax_write_history == [5225]
    assert backend.get_fmax() == 5225


def test_cancelled_session_restores_saved_fmax() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology, initial_fmax_mhz=5225)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    cancellation = CancellationToken()
    cancellation.cancel()
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5200,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        cancellation=cancellation,
        settle=lambda _seconds: None,
    )

    session = engine.run("mock/core-voltage")

    assert session.status == "cancelled"
    assert session.restored_fmax
    assert backend.fmax_write_history == [5200, 5225]
    assert backend.get_fmax() == 5225


def test_failed_fmax_application_still_restores_saved_value() -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = MockCurveOptimizerBackend(topology, initial_fmax_mhz=5225)
    backend.fail_on_fmax_write_number = 1
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5250,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(BackendError, match="injected mock FMax write failure"):
        engine.run("mock/core-voltage")

    assert backend.get_offsets() == {0: 0, 1: 0}
    assert backend.get_fmax() == 5225
    assert backend.fmax_write_history == [5225]
    assert engine.state_machine.state is SessionState.FAILED


def test_fmax_restore_failure_is_reported_after_co_reaches_zero() -> None:
    class FailingFmaxRestoreBackend(MockCurveOptimizerBackend):
        def set_fmax(self, megahertz: int) -> None:
            if megahertz == 5225 and self.get_fmax() != 5225:
                raise BackendError("persistent FMax restore failure")
            super().set_fmax(megahertz)

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = FailingFmaxRestoreBackend(topology, initial_fmax_mhz=5225)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5250,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(BackendError, match="FMax=5225 MHz"):
        engine.run("mock/core-voltage")

    assert backend.get_offsets() == {0: 0, 1: 0}
    assert backend.get_fmax() == 5250
    assert engine.state_machine.state is SessionState.FAILED


def test_fmax_is_restored_even_when_co_restoration_fails() -> None:
    class FailingCoRestoreBackend(MockCurveOptimizerBackend):
        def set_all_offsets(self, offset: int) -> None:
            if offset == 0:
                raise BackendError("persistent CO restore failure")
            super().set_all_offsets(offset)

    topology = CoreTopology({0: (0,), 1: (1,)})
    backend = FailingCoRestoreBackend(topology, initial_fmax_mhz=5225)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, {0: 0, 1: -7})
    engine = AlignmentEngine(
        backend=backend,
        fmax_backend=backend,
        target_fmax_mhz=5250,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=MockCoreRankingProvider(topology, [0, 1]),
        cpu_info=CpuInfo("AuthenticAMD", "Mock Ryzen", 2, 2, False),
        settle=lambda _seconds: None,
    )

    with pytest.raises(BackendError, match="all-core CO=0"):
        engine.run("mock/core-voltage")

    assert backend.get_fmax() == 5225
    assert backend.fmax_write_history == [5250, 5225]
    assert engine.state_machine.state is SessionState.FAILED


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
