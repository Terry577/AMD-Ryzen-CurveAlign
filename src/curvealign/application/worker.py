"""Qt background workers for alignment, environment checks, and smoke tests."""

from __future__ import annotations

import logging
from dataclasses import dataclass, field
from pathlib import Path
from threading import Event
from typing import Any, cast

from PySide6.QtCore import QObject, Signal, Slot

from curvealign.algorithm.aligner import AlignmentEngine
from curvealign.application.controller import run_hardware_smoke_test
from curvealign.domain.protocols import CurveOptimizerBackend
from curvealign.infrastructure.persistence.result_store import write_report_bundle
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient
from curvealign.infrastructure.smu.ryzen_smu_cli import RyzenSmuCliReader


@dataclass
class TargetContinuationRequest:
    """Cross-thread response object for the between-profile risk confirmation."""

    completed_target_v: float
    next_target_v: float
    continue_testing: bool = False
    answered: Event = field(default_factory=Event)


class AlignmentWorker(QObject):
    """Execute one complete alignment session outside the GUI thread."""

    state_changed = Signal(str)
    core_started = Signal(int, int, int)
    baseline_completed = Signal(int, float, int, int)
    ranking_updated = Signal(object)
    reference_selected = Signal(int, float, int)
    layout_verified = Signal(object)
    candidate_started = Signal(int, int, float)
    inherited_start_used = Signal(int, int)
    inherited_start_reversed = Signal(int, int)
    voltage_updated = Signal(int, int, float, float, int, int)
    core_completed = Signal(int, int, str, float, float, float, int, int)
    default_profile_started = Signal()
    voltage_profile_started = Signal(float)
    profile_candidate_started = Signal(float, int, int)
    voltage_profile_completed = Signal(object)
    target_confirmation_requested = Signal(object)
    progress_updated = Signal(int)
    fmax_saved = Signal(int, int)
    fmax_applied = Signal(int, int)
    fmax_restore_started = Signal(int)
    fmax_restore_completed = Signal(bool, int)
    restore_started = Signal()
    restore_completed = Signal(bool)
    session_completed = Signal(object, object)
    session_failed = Signal(str)
    finished = Signal()

    def __init__(
        self,
        engine: AlignmentEngine,
        *,
        sensor_id: str,
        output_directory: Path,
        configuration: dict[str, Any],
        logger: logging.Logger,
    ) -> None:
        super().__init__()
        self._engine = engine
        self._sensor_id = sensor_id
        self._output_directory = output_directory
        self._configuration = configuration
        self._logger = logger
        self._pending_target_request: TargetContinuationRequest | None = None
        self._engine.set_event_callback(self.event_callback)
        self._engine.set_target_decision_callback(self.target_decision_callback)

    def event_callback(self, event: str, payload: dict[str, object]) -> None:
        """Translate hardware-independent engine events into Qt signals."""
        if event == "voltage_updated":
            self._logger.debug("%s %s", event, payload)
        else:
            self._logger.info("%s %s", event, payload)
        if event == "state_changed":
            self.state_changed.emit(str(payload["state"]))
        elif event == "core_started":
            self.core_started.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["rank"])),
                int(cast(Any, payload["total_cores"])),
            )
        elif event == "candidate_started":
            self.candidate_started.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["offset"])),
                float(cast(Any, payload["reference_voltage_v"])),
            )
        elif event == "inherited_start_used":
            self.inherited_start_used.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["inherited_offset"])),
            )
        elif event == "inherited_start_reversed":
            self.inherited_start_reversed.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["inherited_offset"])),
            )
        elif event == "baseline_completed":
            self.baseline_completed.emit(
                int(cast(Any, payload["core_id"])),
                float(cast(Any, payload["voltage_v"])),
                int(cast(Any, payload["scanned_cores"])),
                int(cast(Any, payload["total_cores"])),
            )
        elif event == "ranking_updated":
            self.ranking_updated.emit(list(cast(list[int], payload["ranking"])))
        elif event == "reference_selected":
            self.reference_selected.emit(
                int(cast(Any, payload["core_id"])),
                float(cast(Any, payload["voltage_v"])),
                int(cast(Any, payload["original_rank"])),
            )
        elif event == "layout_verified":
            self.layout_verified.emit(dict(cast(dict[int, int], payload["offsets"])))
        elif event == "voltage_updated":
            self.voltage_updated.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["offset"])),
                float(cast(Any, payload["voltage_v"])),
                float(cast(Any, payload["reference_voltage_v"])),
                int(cast(Any, payload["sample_count"])),
                int(cast(Any, payload["required_samples"])),
            )
        elif event == "core_completed":
            completed = int(cast(Any, payload["completed_cores"]))
            total = int(cast(Any, payload["total_cores"]))
            self.core_completed.emit(
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["result_offset"])),
                str(payload["status"]),
                float(cast(Any, payload["measured_voltage_v"])),
                float(cast(Any, payload["reference_voltage_v"])),
                float(cast(Any, payload["voltage_delta_v"])),
                completed,
                total,
            )
            self.progress_updated.emit(round(completed / total * 100))
        elif event == "default_profile_started":
            self.default_profile_started.emit()
        elif event == "voltage_profile_started":
            self.voltage_profile_started.emit(float(cast(Any, payload["target_voltage_v"])))
        elif event == "profile_candidate_started":
            self.profile_candidate_started.emit(
                float(cast(Any, payload["target_voltage_v"])),
                int(cast(Any, payload["core_id"])),
                int(cast(Any, payload["offset"])),
            )
        elif event == "voltage_profile_completed":
            self.voltage_profile_completed.emit(payload["profile"])
        elif event == "fmax_saved":
            self.fmax_saved.emit(
                int(cast(Any, payload["original_fmax_mhz"])),
                int(cast(Any, payload["target_fmax_mhz"])),
            )
        elif event == "fmax_applied":
            self.fmax_applied.emit(
                int(cast(Any, payload["original_fmax_mhz"])),
                int(cast(Any, payload["target_fmax_mhz"])),
            )
        elif event == "fmax_restore_started":
            self.fmax_restore_started.emit(int(cast(Any, payload["original_fmax_mhz"])))
        elif event == "fmax_restore_completed":
            self.fmax_restore_completed.emit(
                bool(payload["success"]),
                int(cast(Any, payload["original_fmax_mhz"])),
            )
        elif event == "restore_started":
            self.restore_started.emit()
        elif event == "restore_completed":
            self.restore_completed.emit(bool(payload["success"]))

    def request_stop(self) -> None:
        """Cooperatively request cancellation; safe to call from the GUI thread."""
        self._engine.request_cancel()
        request = self._pending_target_request
        if request is not None:
            request.continue_testing = False
            request.answered.set()

    def target_decision_callback(
        self,
        completed_target_v: float,
        next_target_v: float,
    ) -> bool:
        """Ask the GUI thread whether the next, riskier voltage target should run."""
        request = TargetContinuationRequest(completed_target_v, next_target_v)
        self._pending_target_request = request
        self.target_confirmation_requested.emit(request)
        request.answered.wait()
        self._pending_target_request = None
        return request.continue_testing

    @Slot()
    def run(self) -> None:
        """Run, export, and always signal thread completion."""
        try:
            self._logger.info("alignment session started")
            session = self._engine.run(self._sensor_id)
            paths = write_report_bundle(
                session,
                self._output_directory,
                configuration=self._configuration,
            )
            self._logger.info(
                "alignment session ended status=%s restored=%s",
                session.status,
                session.restored_to_zero,
            )
            self.session_completed.emit(session, paths)
        except Exception as exc:
            self._logger.exception("alignment session failed")
            self.session_failed.emit(str(exc))
        finally:
            self.finished.emit()


class SmuTestWorker(QObject):
    """Run the harmless CLI version/read test outside the GUI thread."""

    completed = Signal(object)
    failed = Signal(str)
    finished = Signal()

    def __init__(
        self,
        executable: Path,
        *,
        supports_fmax: bool = True,
        backend_id: str = "arca",
        backend_version: str = "0.3.0",
    ) -> None:
        super().__init__()
        self._executable = executable
        self._supports_fmax = supports_fmax
        self._backend_id = backend_id
        self._backend_version = backend_version

    @Slot()
    def run(self) -> None:
        try:
            reader = RyzenSmuCliReader(
                self._executable,
                legacy_output=not self._supports_fmax,
            )
            version = reader.version()
            offsets, _ = reader.offsets()
            fmax_mhz: int | None = None
            fmax_error: str | None = None
            if self._supports_fmax:
                try:
                    fmax_mhz, _ = reader.fmax()
                except Exception as exc:
                    fmax_error = str(exc)
            self.completed.emit(
                {
                    "version": version.stdout.strip(),
                    "offsets": offsets,
                    "fmax_mhz": fmax_mhz,
                    "fmax_error": fmax_error,
                    "fmax_supported": self._supports_fmax,
                    "backend_id": self._backend_id,
                    "backend_version": self._backend_version,
                }
            )
        except Exception as exc:
            self.failed.emit(str(exc))
        finally:
            self.finished.emit()


class SensorEnumerationWorker(QObject):
    """Enumerate Sensor Helper voltage rows outside the GUI thread."""

    completed = Signal(object)
    failed = Signal(str)
    finished = Signal()

    def __init__(self, executable: Path) -> None:
        super().__init__()
        self._executable = executable

    @Slot()
    def run(self) -> None:
        try:
            rows = SensorHelperClient(self._executable).enumerate_sensors()
            voltage = [
                row for row in rows if str(row.get("sensor_type", "")).casefold() == "voltage"
            ]
            self.completed.emit(voltage)
        except Exception as exc:
            self.failed.emit(str(exc))
        finally:
            self.finished.emit()


class HardwareSmokeWorker(QObject):
    """Run the explicit zero-only hardware smoke test."""

    completed = Signal(object)
    failed = Signal(str)
    finished = Signal()

    def __init__(self, backend: CurveOptimizerBackend) -> None:
        super().__init__()
        self._backend = backend

    @Slot()
    def run(self) -> None:
        try:
            self.completed.emit(run_hardware_smoke_test(self._backend))
        except Exception as exc:
            self.failed.emit(str(exc))
        finally:
            self.finished.emit()


class HardwareSmokeReadWorker(QObject):
    """Read the current CO layout before asking permission for the zero write."""

    completed = Signal(object)
    failed = Signal(str)
    finished = Signal()

    def __init__(self, backend: CurveOptimizerBackend) -> None:
        super().__init__()
        self._backend = backend

    @Slot()
    def run(self) -> None:
        try:
            self.completed.emit(self._backend.get_offsets())
        except Exception as exc:
            self.failed.emit(str(exc))
        finally:
            self.finished.emit()
