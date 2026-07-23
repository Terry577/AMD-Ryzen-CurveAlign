"""Closed-loop duty-cycle workload pinned with Windows group affinity."""

from __future__ import annotations

import ctypes
import multiprocessing
import os
import queue
import time
from ctypes import wintypes
from typing import Any

import psutil

from curvealign.diagnostics.models import (
    AllLogicalWorkloadProbeResult,
    AllLogicalWorkloadSummary,
    CpuUsageSnapshot,
    DiagnosticStatus,
    LogicalProcessorLocation,
    WorkloadCycle,
    WorkloadProbeResult,
    WorkloadSummary,
)
from curvealign.diagnostics.sensor_analysis import percentile


class _GroupAffinity(ctypes.Structure):
    _fields_ = [
        ("Mask", ctypes.c_size_t),
        ("Group", wintypes.WORD),
        ("Reserved", wintypes.WORD * 3),
    ]


class _ProcessorNumber(ctypes.Structure):
    _fields_ = [
        ("Group", wintypes.WORD),
        ("Number", wintypes.BYTE),
        ("Reserved", wintypes.BYTE),
    ]


def set_current_thread_affinity(target: LogicalProcessorLocation) -> None:
    """Pin the calling Windows thread to exactly one group processor."""
    if os.name != "nt":
        raise OSError("Windows group affinity is only available on Windows")
    win_dll: Any = vars(ctypes)["WinDLL"]
    kernel32 = win_dll("kernel32", use_last_error=True)
    kernel32.GetCurrentThread.restype = wintypes.HANDLE
    kernel32.SetThreadGroupAffinity.argtypes = [
        wintypes.HANDLE,
        ctypes.POINTER(_GroupAffinity),
        ctypes.POINTER(_GroupAffinity),
    ]
    kernel32.SetThreadGroupAffinity.restype = wintypes.BOOL
    requested = _GroupAffinity(
        Mask=1 << target.processor_number,
        Group=target.group,
        Reserved=(wintypes.WORD * 3)(0, 0, 0),
    )
    previous = _GroupAffinity()
    if not kernel32.SetThreadGroupAffinity(
        kernel32.GetCurrentThread(),
        ctypes.byref(requested),
        ctypes.byref(previous),
    ):
        error = int(getattr(ctypes, "get_last_error", lambda: 0)())
        raise OSError(error, "SetThreadGroupAffinity failed")


def current_processor_location() -> tuple[int, int]:
    """Return the current thread's Windows group and processor number."""
    if os.name != "nt":
        raise OSError("Windows processor location is only available on Windows")
    win_dll: Any = vars(ctypes)["WinDLL"]
    kernel32 = win_dll("kernel32", use_last_error=True)
    kernel32.GetCurrentProcessorNumberEx.argtypes = [ctypes.POINTER(_ProcessorNumber)]
    location = _ProcessorNumber()
    kernel32.GetCurrentProcessorNumberEx(ctypes.byref(location))
    return int(location.Group), int(location.Number)


def _worker(
    target: LogicalProcessorLocation,
    load_percent: float,
    period_seconds: float,
    duration_seconds: float,
    output_queue: Any,
) -> None:
    set_current_thread_affinity(target)
    period_ns = int(period_seconds * 1_000_000_000)
    deadline = time.perf_counter_ns() + int(duration_seconds * 1_000_000_000)
    for cycle in _collect_cycles(target, load_percent, period_ns, deadline):
        output_queue.put(cycle)


def _collect_cycles(
    target: LogicalProcessorLocation,
    load_percent: float,
    period_ns: int,
    deadline_ns: int,
) -> list[WorkloadCycle]:
    """Run closed-loop cycles until an absolute deadline."""
    target_busy_ns = period_ns * load_percent / 100.0
    busy_budget_ns = target_busy_ns
    sequence = 0
    accumulator = 1.0
    cycles: list[WorkloadCycle] = []
    while time.perf_counter_ns() < deadline_ns:
        started = time.perf_counter_ns()
        busy_deadline = started + int(max(0, min(period_ns, busy_budget_ns)))
        while time.perf_counter_ns() < busy_deadline:
            accumulator = accumulator * 1.0000001 + 0.0000001
            if accumulator > 10.0:
                accumulator = 1.0
        busy_ended = time.perf_counter_ns()
        busy_ns = busy_ended - started
        sleep_started = busy_ended
        remaining_ns = period_ns - busy_ns
        if remaining_ns > 0:
            time.sleep(remaining_ns / 1_000_000_000)
        ended = time.perf_counter_ns()
        actual_period_ns = ended - started
        sleep_ns = ended - sleep_started
        observed_group, observed_number = current_processor_location()
        held = observed_group == target.group and observed_number == target.processor_number
        sequence += 1
        cycles.append(
            WorkloadCycle(
                sequence=sequence,
                started_ns=started,
                ended_ns=ended,
                busy_ns=busy_ns,
                sleep_ns=sleep_ns,
                observed_group=observed_group,
                observed_processor_number=observed_number,
                affinity_held=held,
            )
        )
        desired_busy_for_actual_period = actual_period_ns * load_percent / 100.0
        busy_budget_ns += 0.5 * (desired_busy_for_actual_period - busy_ns)
        busy_budget_ns = max(0.0, min(float(period_ns), busy_budget_ns))
    return cycles


def _all_logical_worker(
    target: LogicalProcessorLocation,
    load_percent: float,
    period_seconds: float,
    common_start_ns: int,
    phase_offset_ns: int,
    deadline_ns: int,
    output_queue: Any,
) -> None:
    """Run one phase-shifted worker and return its cycles as one queue item."""
    set_current_thread_affinity(target)
    worker_start_ns = common_start_ns + phase_offset_ns
    while True:
        remaining_ns = worker_start_ns - time.perf_counter_ns()
        if remaining_ns <= 0:
            break
        time.sleep(min(remaining_ns / 1_000_000_000, 0.010))
    cycles = _collect_cycles(
        target,
        load_percent,
        int(period_seconds * 1_000_000_000),
        deadline_ns,
    )
    output_queue.put((target.global_id, cycles))


def analyze_workload_probe(
    cycles: list[WorkloadCycle],
    cpu_usage: list[CpuUsageSnapshot],
    *,
    target: LogicalProcessorLocation,
    sibling_global_ids: tuple[int, ...],
    target_load_percent: float,
) -> WorkloadSummary:
    """Analyze duty ratio, period jitter, migration, and per-CPU utilization."""
    if not cycles:
        raise ValueError("workload analysis requires cycles")
    periods_ms = [(cycle.ended_ns - cycle.started_ns) / 1_000_000 for cycle in cycles]
    total_busy = sum(cycle.busy_ns for cycle in cycles)
    total_period = sum(cycle.ended_ns - cycle.started_ns for cycle in cycles)
    target_values = [
        snapshot.usage_percent[target.global_id]
        for snapshot in cpu_usage
        if target.global_id < len(snapshot.usage_percent)
    ]
    sibling_values = [
        snapshot.usage_percent[sibling]
        for snapshot in cpu_usage
        for sibling in sibling_global_ids
        if sibling != target.global_id and sibling < len(snapshot.usage_percent)
    ]
    excluded = set(sibling_global_ids)
    other_means: list[float] = []
    if cpu_usage:
        width = max(len(snapshot.usage_percent) for snapshot in cpu_usage)
        for cpu_id in range(width):
            if cpu_id in excluded:
                continue
            values = [
                snapshot.usage_percent[cpu_id]
                for snapshot in cpu_usage
                if cpu_id < len(snapshot.usage_percent)
            ]
            if values:
                other_means.append(sum(values) / len(values))
    actual_ratio = total_busy / total_period * 100.0
    affinity_held = all(cycle.affinity_held for cycle in cycles)
    migration_count = sum(not cycle.affinity_held for cycle in cycles)
    target_mean = sum(target_values) / len(target_values) if target_values else None
    other_max = max(other_means) if other_means else None
    lower = max(0.0, target_load_percent - 2.0)
    upper = min(100.0, target_load_percent + 3.0)
    if not affinity_held or not lower <= actual_ratio <= upper:
        status = DiagnosticStatus.FAIL
    elif target_mean is None:
        status = DiagnosticStatus.UNVERIFIED
    elif not lower <= target_mean <= upper or (
        other_max is not None and target_mean < other_max + 0.5
    ):
        status = DiagnosticStatus.FAIL
    else:
        status = DiagnosticStatus.PASS
    return WorkloadSummary(
        target_global_id=target.global_id,
        target_load_percent=target_load_percent,
        target_mean_usage_percent=target_mean,
        target_p95_usage_percent=(percentile(target_values, 0.95) if target_values else None),
        sibling_mean_usage_percent=(
            sum(sibling_values) / len(sibling_values) if sibling_values else None
        ),
        other_max_mean_usage_percent=other_max,
        actual_busy_ratio_percent=actual_ratio,
        mean_period_ms=sum(periods_ms) / len(periods_ms),
        p95_period_ms=percentile(periods_ms, 0.95),
        affinity_held=affinity_held,
        migration_count=migration_count,
        status=status,
    )


def analyze_all_logical_workload(
    cycles_by_logical_cpu: dict[int, tuple[WorkloadCycle, ...]],
    baseline_cpu_usage: list[CpuUsageSnapshot],
    cpu_usage: list[CpuUsageSnapshot],
    *,
    targets: tuple[LogicalProcessorLocation, ...],
    target_load_percent: float,
) -> AllLogicalWorkloadSummary:
    """Validate duty ratio, affinity, timing, and utilization across every target."""
    if not targets:
        raise ValueError("all-logical workload requires at least one target")
    target_ids = [target.global_id for target in targets]
    if len(set(target_ids)) != len(target_ids):
        raise ValueError("all-logical workload targets must be unique")
    if set(cycles_by_logical_cpu) != set(target_ids):
        raise ValueError("workload cycles must cover every logical processor")
    if any(not cycles_by_logical_cpu[target_id] for target_id in target_ids):
        raise ValueError("every logical processor requires workload cycles")

    per_busy: dict[int, float] = {}
    all_cycles: list[WorkloadCycle] = []
    for target_id in target_ids:
        cycles = cycles_by_logical_cpu[target_id]
        total_period = sum(cycle.ended_ns - cycle.started_ns for cycle in cycles)
        total_busy = sum(cycle.busy_ns for cycle in cycles)
        per_busy[target_id] = total_busy / total_period * 100.0
        all_cycles.extend(cycles)

    per_baseline: dict[int, float] = {}
    per_usage: dict[int, float] = {}
    for target_id in target_ids:
        baseline_values = [
            snapshot.usage_percent[target_id]
            for snapshot in baseline_cpu_usage
            if target_id < len(snapshot.usage_percent)
        ]
        if baseline_values:
            per_baseline[target_id] = sum(baseline_values) / len(baseline_values)
        values = [
            snapshot.usage_percent[target_id]
            for snapshot in cpu_usage
            if target_id < len(snapshot.usage_percent)
        ]
        if values:
            per_usage[target_id] = sum(values) / len(values)
    per_delta = {
        target_id: per_usage[target_id] - per_baseline[target_id]
        for target_id in target_ids
        if target_id in per_baseline and target_id in per_usage
    }

    periods_ms = [(cycle.ended_ns - cycle.started_ns) / 1_000_000 for cycle in all_cycles]
    busy_values = list(per_busy.values())
    baseline_values = list(per_baseline.values())
    usage_values = list(per_usage.values())
    delta_values = list(per_delta.values())
    affinity_held = all(cycle.affinity_held for cycle in all_cycles)
    migration_count = sum(not cycle.affinity_held for cycle in all_cycles)
    busy_lower = max(0.0, target_load_percent - 2.0)
    busy_upper = min(100.0, target_load_percent + 3.0)
    usage_lower = max(0.0, target_load_percent - 3.0)
    usage_upper = min(100.0, target_load_percent + 7.0)
    mean_baseline = sum(baseline_values) / len(baseline_values) if baseline_values else None
    mean_usage = sum(usage_values) / len(usage_values) if usage_values else None
    mean_delta = sum(delta_values) / len(delta_values) if delta_values else None

    if not affinity_held or any(not busy_lower <= value <= busy_upper for value in busy_values):
        status = DiagnosticStatus.FAIL
    elif (
        len(per_baseline) != len(target_ids)
        or len(per_usage) != len(target_ids)
        or len(per_delta) != len(target_ids)
        or mean_delta is None
    ):
        status = DiagnosticStatus.UNVERIFIED
    elif not usage_lower <= mean_delta <= usage_upper:
        status = DiagnosticStatus.UNVERIFIED
    else:
        status = DiagnosticStatus.PASS

    return AllLogicalWorkloadSummary(
        target_load_percent_per_logical=target_load_percent,
        logical_processor_count=len(target_ids),
        per_logical_busy_ratio_percent=per_busy,
        per_logical_baseline_usage_percent=per_baseline,
        per_logical_mean_usage_percent=per_usage,
        per_logical_load_delta_percent=per_delta,
        mean_busy_ratio_percent=sum(busy_values) / len(busy_values),
        p95_busy_ratio_percent=percentile(busy_values, 0.95),
        mean_baseline_usage_percent=mean_baseline,
        mean_usage_percent=mean_usage,
        mean_load_delta_percent=mean_delta,
        minimum_mean_usage_percent=min(usage_values) if usage_values else None,
        maximum_mean_usage_percent=max(usage_values) if usage_values else None,
        mean_period_ms=sum(periods_ms) / len(periods_ms),
        p95_period_ms=percentile(periods_ms, 0.95),
        affinity_held=affinity_held,
        migration_count=migration_count,
        status=status,
    )


def run_workload_probe(
    target: LogicalProcessorLocation,
    *,
    sibling_global_ids: tuple[int, ...],
    load_percent: float,
    duration_seconds: float,
    period_seconds: float = 0.100,
) -> WorkloadProbeResult:
    """Run the Windows pinned worker and sample per-logical-CPU utilization."""
    if os.name != "nt":
        raise OSError("the real workload probe requires Windows")
    if not 0 < load_percent <= 100:
        raise ValueError("load_percent must be in (0, 100]")
    if duration_seconds <= 0 or period_seconds <= 0:
        raise ValueError("duration and period must be positive")
    context = multiprocessing.get_context("spawn")
    output_queue = context.Queue()
    process = context.Process(
        target=_worker,
        args=(target, load_percent, period_seconds, duration_seconds, output_queue),
        name="CurveAlign-LightLoad",
    )
    psutil.cpu_percent(percpu=True)
    process.start()
    cpu_usage: list[CpuUsageSnapshot] = []
    while process.is_alive():
        values = tuple(float(value) for value in psutil.cpu_percent(interval=0.25, percpu=True))
        cpu_usage.append(
            CpuUsageSnapshot(
                monotonic_ns=time.perf_counter_ns(),
                usage_percent=values,
            )
        )
    process.join(timeout=2.0)
    if process.exitcode != 0:
        raise RuntimeError(f"workload worker exited with code {process.exitcode}")
    cycles: list[WorkloadCycle] = []
    while True:
        try:
            cycles.append(output_queue.get_nowait())
        except queue.Empty:
            break
    summary = analyze_workload_probe(
        cycles,
        cpu_usage,
        target=target,
        sibling_global_ids=sibling_global_ids,
        target_load_percent=load_percent,
    )
    return WorkloadProbeResult(tuple(cycles), tuple(cpu_usage), summary)


def run_all_logical_workload_probe(
    targets: tuple[LogicalProcessorLocation, ...],
    *,
    load_percent: float,
    duration_seconds: float,
    period_seconds: float = 0.100,
    startup_lead_seconds: float = 2.0,
) -> AllLogicalWorkloadProbeResult:
    """Run one staggered, affinity-pinned light-load process per logical CPU."""
    if os.name != "nt":
        raise OSError("the real all-logical workload probe requires Windows")
    if not targets:
        raise ValueError("at least one logical processor is required")
    if not 0 < load_percent <= 100:
        raise ValueError("load_percent must be in (0, 100]")
    if duration_seconds <= 0 or period_seconds <= 0 or startup_lead_seconds <= 0:
        raise ValueError("duration, period, and startup lead must be positive")
    if len({target.global_id for target in targets}) != len(targets):
        raise ValueError("logical processor targets must be unique")

    ordered_targets = tuple(sorted(targets, key=lambda target: target.global_id))
    context = multiprocessing.get_context("spawn")
    output_queue = context.Queue()
    baseline_cpu_usage: list[CpuUsageSnapshot] = []
    psutil.cpu_percent(percpu=True)
    for _ in range(4):
        values = tuple(float(value) for value in psutil.cpu_percent(interval=0.25, percpu=True))
        baseline_cpu_usage.append(
            CpuUsageSnapshot(
                monotonic_ns=time.perf_counter_ns(),
                usage_percent=values,
            )
        )
    common_start_ns = time.perf_counter_ns() + int(startup_lead_seconds * 1_000_000_000)
    deadline_ns = common_start_ns + int(duration_seconds * 1_000_000_000)
    period_ns = int(period_seconds * 1_000_000_000)
    processes = []
    for index, target in enumerate(ordered_targets):
        phase_offset_ns = int(period_ns * index / len(ordered_targets))
        process = context.Process(
            target=_all_logical_worker,
            args=(
                target,
                load_percent,
                period_seconds,
                common_start_ns,
                phase_offset_ns,
                deadline_ns,
                output_queue,
            ),
            name=f"CurveAlign-LightLoad-{target.global_id}",
        )
        processes.append(process)

    collected: dict[int, tuple[WorkloadCycle, ...]] = {}
    cpu_usage: list[CpuUsageSnapshot] = []
    try:
        for process in processes:
            process.start()
        while any(process.is_alive() for process in processes):
            values = tuple(float(value) for value in psutil.cpu_percent(interval=0.25, percpu=True))
            sampled_ns = time.perf_counter_ns()
            if common_start_ns <= sampled_ns <= deadline_ns + 500_000_000:
                cpu_usage.append(
                    CpuUsageSnapshot(
                        monotonic_ns=sampled_ns,
                        usage_percent=values,
                    )
                )
            while True:
                try:
                    target_id, cycles = output_queue.get_nowait()
                except queue.Empty:
                    break
                collected[int(target_id)] = tuple(cycles)
        for process in processes:
            process.join(timeout=2.0)
            if process.exitcode != 0:
                raise RuntimeError(
                    f"workload worker {process.name} exited with code {process.exitcode}"
                )
        while len(collected) < len(ordered_targets):
            try:
                target_id, cycles = output_queue.get(timeout=1.0)
            except queue.Empty as exc:
                raise RuntimeError("workload worker results were incomplete") from exc
            collected[int(target_id)] = tuple(cycles)
    finally:
        for process in processes:
            if process.is_alive():
                process.terminate()
            process.join(timeout=1.0)

    normalized = {target.global_id: collected[target.global_id] for target in ordered_targets}
    summary = analyze_all_logical_workload(
        normalized,
        baseline_cpu_usage,
        cpu_usage,
        targets=ordered_targets,
        target_load_percent=load_percent,
    )
    return AllLogicalWorkloadProbeResult(
        cycles_by_logical_cpu=normalized,
        baseline_cpu_usage=tuple(baseline_cpu_usage),
        cpu_usage=tuple(cpu_usage),
        summary=summary,
    )
