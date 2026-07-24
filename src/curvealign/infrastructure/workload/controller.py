"""Persistent staggered all-logical-processor light workload."""

from __future__ import annotations

import multiprocessing
import os
import time
from typing import Any

from curvealign.diagnostics.models import LogicalProcessorLocation
from curvealign.infrastructure.workload.light_load import (
    current_processor_location,
    set_current_thread_affinity,
)


def _persistent_worker(
    target: LogicalProcessorLocation,
    load_percent: float,
    period_seconds: float,
    common_start_ns: int,
    phase_offset_ns: int,
    stop_event: Any,
) -> None:
    set_current_thread_affinity(target)
    period_ns = int(period_seconds * 1_000_000_000)
    busy_budget_ns = period_ns * load_percent / 100.0
    target_start_ns = common_start_ns + phase_offset_ns
    while not stop_event.is_set():
        remaining_ns = target_start_ns - time.perf_counter_ns()
        if remaining_ns <= 0:
            break
        stop_event.wait(min(remaining_ns / 1_000_000_000, 0.010))
    accumulator = 1.0
    while not stop_event.is_set():
        started_ns = time.perf_counter_ns()
        busy_deadline_ns = started_ns + int(max(0.0, min(period_ns, busy_budget_ns)))
        while time.perf_counter_ns() < busy_deadline_ns:
            accumulator = accumulator * 1.0000001 + 0.0000001
            if accumulator > 10.0:
                accumulator = 1.0
        busy_ended_ns = time.perf_counter_ns()
        busy_ns = busy_ended_ns - started_ns
        remaining_ns = period_ns - busy_ns
        if remaining_ns > 0:
            stop_event.wait(remaining_ns / 1_000_000_000)
        ended_ns = time.perf_counter_ns()
        desired_busy_ns = (ended_ns - started_ns) * load_percent / 100.0
        busy_budget_ns += 0.5 * (desired_busy_ns - busy_ns)
        busy_budget_ns = max(0.0, min(float(period_ns), busy_budget_ns))
        observed_group, observed_number = current_processor_location()
        if observed_group != target.group or observed_number != target.processor_number:
            raise RuntimeError(f"workload affinity moved from logical processor {target.global_id}")


class AllLogicalWorkloadController:
    """Start and health-check one staggered worker per logical processor."""

    def __init__(
        self,
        targets: tuple[LogicalProcessorLocation, ...],
        *,
        load_percent: float = 5.0,
        period_seconds: float = 0.100,
    ) -> None:
        if os.name != "nt":
            raise OSError("the product workload controller requires Windows")
        if not targets:
            raise ValueError("at least one logical processor is required")
        if not 0 < load_percent <= 100:
            raise ValueError("load_percent must be in (0, 100]")
        if period_seconds <= 0:
            raise ValueError("period_seconds must be positive")
        self._targets = tuple(sorted(targets, key=lambda item: item.global_id))
        self._load_percent = load_percent
        self._period_seconds = period_seconds
        self._context = multiprocessing.get_context("spawn")
        self._stop_event: Any = None
        self._processes: list[Any] = []

    @property
    def worker_count(self) -> int:
        """Return the configured logical worker count."""
        return len(self._targets)

    @property
    def active_worker_count(self) -> int:
        """Return the number of currently alive workers."""
        return sum(process.is_alive() for process in self._processes)

    def start(self, _logical_cpu_id: int) -> None:
        """Start all logical workers; repeated calls are health checks/no-ops."""
        if self._processes:
            if not self.is_running():
                raise RuntimeError("one or more light-workload workers exited")
            return
        self._stop_event = self._context.Event()
        common_start_ns = time.perf_counter_ns() + 1_000_000_000
        period_ns = int(self._period_seconds * 1_000_000_000)
        for index, target in enumerate(self._targets):
            phase_offset_ns = int(period_ns * index / len(self._targets))
            process = self._context.Process(
                target=_persistent_worker,
                args=(
                    target,
                    self._load_percent,
                    self._period_seconds,
                    common_start_ns,
                    phase_offset_ns,
                    self._stop_event,
                ),
                name=f"CurveAlign-Load-{target.global_id}",
            )
            process.start()
            self._processes.append(process)
        time.sleep(1.2)
        if not self.is_running():
            self.stop()
            raise RuntimeError("failed to start every light-workload worker")

    def stop(self) -> None:
        """Stop every worker gracefully, then terminate only if one is stuck."""
        if self._stop_event is not None:
            self._stop_event.set()
        for process in self._processes:
            process.join(timeout=2.0)
            if process.is_alive():
                process.terminate()
                process.join(timeout=1.0)
        self._processes.clear()
        self._stop_event = None

    def is_running(self) -> bool:
        """Return true only while every configured worker is alive."""
        return bool(self._processes) and self.active_worker_count == len(self._targets)


class ExternalWorkloadController:
    """Leave load generation entirely to user-managed external software."""

    def __init__(self) -> None:
        self._session_active = False

    def start(self, _logical_cpu_id: int) -> None:
        """Mark the measurement session active without starting any process."""
        self._session_active = True

    def stop(self) -> None:
        """End local bookkeeping without touching the external workload."""
        self._session_active = False

    def is_running(self) -> bool:
        """Allow measurement while external load health remains unverifiable."""
        return self._session_active
