"""Qt background workers for alignment, environment checks, and smoke tests."""

from __future__ import annotations

import logging
from pathlib import Path
from typing import Any, cast

from PySide6.QtCore import QObject, Signal, Slot

from curvealign.algorithm.aligner import AlignmentEngine
from curvealign.application.controller import run_hardware_smoke_test
from curvealign.domain.protocols import CurveOptimizerBackend
from curvealign.infrastructure.persistence.result_store import write_report_bundle
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient
from curvealign.infrastructure.smu.ryzen_smu_cli import RyzenSmuCliReader


class AlignmentWorker(QObject):
    """Execute one complete alignment session outside the GUI thread."""

    state_changed = Signal(str)
    core_started = Signal(int, int, int)
    baseline_completed = Signal(int, float, int, int)
    reference_selected = Signal(int, float, int)
    reference_refresh_started = Signal(int, int, int)
    reference_refreshed = Signal(int, int, int, float)
    layout_verified = Signal(object)
    candidate_started = Signal(int, int, float)
    voltage_updated = Signal(int, int, float, float, int, int)
    core_completed = Signal(int, int, str, int, int)
    progress_updated = Signal(int)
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
        self._engine.set_event_callback(self.event_callback)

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
        elif event == "baseline_completed":
            self.baseline_completed.emit(
                int(cast(Any, payload["core_id"])),
                float(cast(Any, payload["voltage_v"])),
                int(cast(Any, payload["scanned_cores"])),
                int(cast(Any, payload["total_cores"])),
            )
        elif event == "reference_selected":
            self.reference_selected.emit(
                int(cast(Any, payload["core_id"])),
                float(cast(Any, payload["voltage_v"])),
                int(cast(Any, payload["original_rank"])),
            )
        elif event == "reference_refresh_started":
            self.reference_refresh_started.emit(
                int(cast(Any, payload["reference_core_id"])),
                int(cast(Any, payload["target_core_id"])),
                int(cast(Any, payload["offset"])),
            )
        elif event == "reference_refreshed":
            self.reference_refreshed.emit(
                int(cast(Any, payload["reference_core_id"])),
                int(cast(Any, payload["target_core_id"])),
                int(cast(Any, payload["offset"])),
                float(cast(Any, payload["voltage_v"])),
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
                completed,
                total,
            )
            self.progress_updated.emit(round(completed / total * 100))
        elif event == "restore_started":
            self.restore_started.emit()
        elif event == "restore_completed":
            self.restore_completed.emit(bool(payload["success"]))

    def request_stop(self) -> None:
        """Cooperatively request cancellation; safe to call from the GUI thread."""
        self._engine.request_cancel()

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

    def __init__(self, executable: Path) -> None:
        super().__init__()
        self._executable = executable

    @Slot()
    def run(self) -> None:
        try:
            reader = RyzenSmuCliReader(self._executable)
            version = reader.version()
            offsets, _ = reader.offsets()
            self.completed.emit(
                {
                    "version": version.stdout.strip(),
                    "offsets": offsets,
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
