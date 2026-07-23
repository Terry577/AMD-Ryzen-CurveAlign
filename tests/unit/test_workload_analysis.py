import queue
from unittest.mock import patch

import pytest

from curvealign.diagnostics.models import (
    CpuUsageSnapshot,
    DiagnosticStatus,
    LogicalProcessorLocation,
    WorkloadCycle,
)
from curvealign.infrastructure.workload import light_load


def cycles(*, affinity: bool = True, busy_percent: float = 5.0) -> list[WorkloadCycle]:
    result = []
    for index in range(10):
        period_ns = 100_000_000
        result.append(
            WorkloadCycle(
                sequence=index + 1,
                started_ns=index * period_ns,
                ended_ns=(index + 1) * period_ns,
                busy_ns=int(period_ns * busy_percent / 100),
                sleep_ns=int(period_ns * (100 - busy_percent) / 100),
                observed_group=0,
                observed_processor_number=0 if affinity else 1,
                affinity_held=affinity,
            )
        )
    return result


def test_workload_summary_pass_and_affinity_failure() -> None:
    target = LogicalProcessorLocation(0, 0, 0)
    usage = [CpuUsageSnapshot(index, (5.0, 0.0, 1.0, 0.0)) for index in range(5)]
    passed = light_load.analyze_workload_probe(
        cycles(),
        usage,
        target=target,
        sibling_global_ids=(0, 1),
        target_load_percent=5.0,
    )
    assert passed.status is DiagnosticStatus.PASS
    assert passed.actual_busy_ratio_percent == 5.0
    assert passed.target_p95_usage_percent == 5.0

    failed = light_load.analyze_workload_probe(
        cycles(affinity=False),
        usage,
        target=target,
        sibling_global_ids=(0, 1),
        target_load_percent=5.0,
    )
    assert failed.status is DiagnosticStatus.FAIL
    assert failed.migration_count == 10


def test_workload_without_cpu_counter_is_unverified() -> None:
    summary = light_load.analyze_workload_probe(
        cycles(),
        [],
        target=LogicalProcessorLocation(0, 0, 0),
        sibling_global_ids=(0,),
        target_load_percent=5.0,
    )
    assert summary.status is DiagnosticStatus.UNVERIFIED
    with pytest.raises(ValueError):
        light_load.analyze_workload_probe(
            [],
            [],
            target=LogicalProcessorLocation(0, 0, 0),
            sibling_global_ids=(0,),
            target_load_percent=5.0,
        )


def test_all_logical_workload_summary_pass_and_affinity_failure() -> None:
    targets = tuple(LogicalProcessorLocation(index, 0, index) for index in range(4))
    cycles_by_cpu = {
        target.global_id: tuple(
            WorkloadCycle(
                sequence=cycle.sequence,
                started_ns=cycle.started_ns,
                ended_ns=cycle.ended_ns,
                busy_ns=cycle.busy_ns,
                sleep_ns=cycle.sleep_ns,
                observed_group=target.group,
                observed_processor_number=target.processor_number,
                affinity_held=True,
            )
            for cycle in cycles()
        )
        for target in targets
    }
    baseline = [CpuUsageSnapshot(index, (0.0, 0.0, 0.0, 0.0)) for index in range(5)]
    usage = [CpuUsageSnapshot(index, (5.0, 5.0, 5.0, 5.0)) for index in range(5)]
    passed = light_load.analyze_all_logical_workload(
        cycles_by_cpu,
        baseline,
        usage,
        targets=targets,
        target_load_percent=5.0,
    )
    assert passed.status is DiagnosticStatus.PASS
    assert passed.logical_processor_count == 4
    assert passed.mean_busy_ratio_percent == 5.0
    assert passed.affinity_held

    failed_cycles = dict(cycles_by_cpu)
    failed_cycles[3] = tuple(
        WorkloadCycle(
            sequence=cycle.sequence,
            started_ns=cycle.started_ns,
            ended_ns=cycle.ended_ns,
            busy_ns=cycle.busy_ns,
            sleep_ns=cycle.sleep_ns,
            observed_group=0,
            observed_processor_number=2,
            affinity_held=False,
        )
        for cycle in cycles()
    )
    failed = light_load.analyze_all_logical_workload(
        failed_cycles,
        baseline,
        usage,
        targets=targets,
        target_load_percent=5.0,
    )
    assert failed.status is DiagnosticStatus.FAIL
    assert failed.migration_count == 10


def test_all_logical_workload_counter_noise_is_unverified_not_failed() -> None:
    targets = tuple(LogicalProcessorLocation(index, 0, index) for index in range(2))
    cycles_by_cpu = {target.global_id: tuple(cycles()) for target in targets}
    baseline = [CpuUsageSnapshot(0, (20.0, 20.0))]
    usage = [CpuUsageSnapshot(1, (40.0, 40.0))]

    summary = light_load.analyze_all_logical_workload(
        cycles_by_cpu,
        baseline,
        usage,
        targets=targets,
        target_load_percent=5.0,
    )

    assert summary.mean_load_delta_percent == 20.0
    assert summary.affinity_held
    assert summary.status is DiagnosticStatus.UNVERIFIED


def test_real_affinity_and_probe_reject_non_windows() -> None:
    target = LogicalProcessorLocation(0, 0, 0)
    with patch.object(light_load.os, "name", "posix"):
        with pytest.raises(OSError):
            light_load.set_current_thread_affinity(target)
        with pytest.raises(OSError):
            light_load.current_processor_location()
        with pytest.raises(OSError):
            light_load.run_workload_probe(
                target,
                sibling_global_ids=(0,),
                load_percent=5,
                duration_seconds=1,
            )
        with pytest.raises(OSError):
            light_load.run_all_logical_workload_probe(
                (target,),
                load_percent=5,
                duration_seconds=1,
            )


def test_worker_closed_loop_emits_cycles(monkeypatch) -> None:
    target = LogicalProcessorLocation(0, 0, 0)
    output: queue.Queue = queue.Queue()
    monkeypatch.setattr(light_load, "set_current_thread_affinity", lambda _target: None)
    monkeypatch.setattr(light_load, "current_processor_location", lambda: (0, 0))
    light_load._worker(target, 5.0, 0.02, 0.06, output)
    emitted = []
    while not output.empty():
        emitted.append(output.get())
    assert emitted
    assert all(item.affinity_held for item in emitted)
