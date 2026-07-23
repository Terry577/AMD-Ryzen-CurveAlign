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
    target_busy_ns = period_ns * load_percent / 100.0
    busy_budget_ns = target_busy_ns
    deadline = time.perf_counter_ns() + int(duration_seconds * 1_000_000_000)
    sequence = 0
    accumulator = 1.0
    while time.perf_counter_ns() < deadline:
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
        output_queue.put(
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
