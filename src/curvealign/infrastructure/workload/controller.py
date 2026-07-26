"""Persistent AVX2 all-logical-processor memory workload."""

from __future__ import annotations

import json
import queue
import subprocess
import sys
import threading
import time
from pathlib import Path
from typing import Any, TextIO

from curvealign.diagnostics.models import LogicalProcessorLocation


class AllLogicalWorkloadController:
    """Run and health-check the bundled AVX2 memory workload helper."""

    def __init__(
        self,
        executable: Path,
        targets: tuple[LogicalProcessorLocation, ...],
        *,
        memory_allocation_percent: float = 5.0,
        startup_timeout_seconds: float = 120.0,
        heartbeat_timeout_seconds: float = 5.0,
    ) -> None:
        if sys.platform != "win32":
            raise OSError("the product workload controller requires Windows")
        resolved = executable.expanduser().resolve()
        if not resolved.is_file():
            raise FileNotFoundError(f"workload helper not found: {resolved}")
        if not targets:
            raise ValueError("at least one logical processor is required")
        if len({target.global_id for target in targets}) != len(targets):
            raise ValueError("logical processor targets must be unique")
        if not 1.0 <= memory_allocation_percent <= 25.0:
            raise ValueError("memory allocation percent must be in [1, 25]")
        if startup_timeout_seconds <= 0 or heartbeat_timeout_seconds <= 0:
            raise ValueError("workload timeouts must be positive")

        self._executable: Path = resolved
        self._targets: tuple[LogicalProcessorLocation, ...] = tuple(
            sorted(targets, key=lambda item: item.global_id)
        )
        self._memory_allocation_percent: float = memory_allocation_percent
        self._startup_timeout_seconds: float = startup_timeout_seconds
        self._heartbeat_timeout_seconds: float = heartbeat_timeout_seconds
        self._process: subprocess.Popen[str] | None = None
        self._reader_thread: threading.Thread | None = None
        self._messages: queue.Queue[dict[str, Any]] = queue.Queue()
        self._failure: str | None = None
        self._active_worker_count: int = 0
        self._allocated_bytes: int = 0
        self._instruction_set: str = ""
        self._load_profile: str = ""
        self._last_heartbeat_at: float | None = None

    @property
    def worker_count(self) -> int:
        """Return the configured logical worker count."""
        return len(self._targets)

    @property
    def active_worker_count(self) -> int:
        """Return the most recently reported live worker count."""
        self._drain_messages()
        return self._active_worker_count

    @property
    def allocated_bytes(self) -> int:
        """Return the helper-confirmed process-wide memory allocation."""
        return self._allocated_bytes

    @property
    def instruction_set(self) -> str:
        """Return the helper-confirmed SIMD implementation."""
        return self._instruction_set

    @property
    def load_profile(self) -> str:
        """Return the helper-confirmed workload safety profile."""
        return self._load_profile

    def start(self, _logical_cpu_id: int) -> None:
        """Start every pinned worker; repeated calls are health checks."""
        if self._process is not None:
            if not self.is_running():
                detail = self._failure or "workload helper stopped responding"
                raise RuntimeError(detail)
            return

        target_specification = ",".join(
            f"{target.group}:{target.processor_number}" for target in self._targets
        )
        command = [
            str(self._executable),
            "run",
            "--memory-percent",
            format(self._memory_allocation_percent, "g"),
            "--targets",
            target_specification,
        ]
        try:
            self._process = subprocess.Popen(
                command,
                stdin=subprocess.PIPE,
                stdout=subprocess.PIPE,
                stderr=subprocess.DEVNULL,
                text=True,
                encoding="utf-8",
                errors="replace",
                bufsize=1,
                shell=False,
                creationflags=int(getattr(subprocess, "CREATE_NO_WINDOW", 0)),
            )
        except OSError as exc:
            self._process = None
            raise RuntimeError(f"could not start workload helper: {exc}") from exc

        assert self._process.stdout is not None
        self._reader_thread = threading.Thread(
            target=self._read_messages,
            args=(self._process.stdout,),
            name="CurveAlign-Workload-Reader",
            daemon=True,
        )
        self._reader_thread.start()
        deadline = time.monotonic() + self._startup_timeout_seconds
        try:
            while time.monotonic() < deadline:
                if self._process.poll() is not None:
                    self._drain_messages()
                    detail = self._failure or (
                        f"workload helper exited with code {self._process.returncode}"
                    )
                    raise RuntimeError(detail)
                try:
                    message = self._messages.get(
                        timeout=min(0.1, max(0.0, deadline - time.monotonic()))
                    )
                except queue.Empty:
                    continue
                self._handle_message(message)
                if self._failure is not None:
                    raise RuntimeError(self._failure)
                if message.get("kind") == "ready":
                    if self._active_worker_count != self.worker_count:
                        raise RuntimeError("workload helper started an incomplete worker set")
                    return
            raise TimeoutError("timed out while preparing the AVX2 memory workload")
        except Exception:
            self.stop()
            raise

    def stop(self) -> None:
        """Ask the helper to stop, then terminate it only if graceful exit fails."""
        process = self._process
        if process is None:
            return
        if process.poll() is None and process.stdin is not None:
            try:
                process.stdin.write("stop\n")
                process.stdin.flush()
            except OSError:
                pass
        try:
            process.wait(timeout=6.0)
        except subprocess.TimeoutExpired:
            process.terminate()
            try:
                process.wait(timeout=2.0)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait(timeout=2.0)
        if self._reader_thread is not None:
            self._reader_thread.join(timeout=1.0)
        self._process = None
        self._reader_thread = None
        self._active_worker_count = 0
        self._last_heartbeat_at = None

    def is_running(self) -> bool:
        """Return true only while the process and every AVX2 worker are healthy."""
        process = self._process
        if process is None or process.poll() is not None:
            return False
        self._drain_messages()
        if (
            self._failure is not None
            or self._active_worker_count != self.worker_count
            or self._last_heartbeat_at is None
        ):
            return False
        return time.monotonic() - self._last_heartbeat_at <= self._heartbeat_timeout_seconds

    def _read_messages(self, stdout: TextIO) -> None:
        for line in stdout:
            if not line.strip():
                continue
            try:
                value = json.loads(line)
            except json.JSONDecodeError:
                self._messages.put(
                    {
                        "kind": "error",
                        "message": "workload helper emitted invalid JSON",
                    }
                )
                continue
            if not isinstance(value, dict):
                self._messages.put(
                    {
                        "kind": "error",
                        "message": "workload helper emitted a non-object message",
                    }
                )
                continue
            self._messages.put(value)

    def _drain_messages(self) -> None:
        while True:
            try:
                message = self._messages.get_nowait()
            except queue.Empty:
                return
            self._handle_message(message)

    def _handle_message(self, message: dict[str, Any]) -> None:
        kind = message.get("kind")
        if kind == "ready":
            self._active_worker_count = int(message.get("worker_count", 0))
            self._allocated_bytes = int(message.get("allocated_bytes", 0))
            self._instruction_set = str(message.get("instruction_set", ""))
            if self._instruction_set != "AVX2":
                self._failure = "workload helper did not confirm AVX2"
                return
            self._load_profile = str(message.get("load_profile", ""))
            if self._load_profile != "continuous_low_priority":
                self._failure = (
                    "workload helper did not confirm the continuous low-priority profile"
                )
                return
            self._last_heartbeat_at = time.monotonic()
        elif kind == "heartbeat":
            self._active_worker_count = int(message.get("active_workers", 0))
            self._last_heartbeat_at = time.monotonic()
        elif kind == "error":
            self._failure = str(message.get("message", "workload helper failed"))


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
