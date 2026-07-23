"""Crash-recovery marker persistence."""

import json
import os
from dataclasses import asdict, dataclass
from datetime import UTC, datetime
from pathlib import Path
from typing import Any


@dataclass(frozen=True)
class RecoveryRecord:
    """Minimum state needed to demand restoration on the next launch."""

    session_id: str
    cpu_model: str
    initial_offsets: dict[int, int]
    state: str
    current_core: int | None
    current_candidate_offset: int | None
    needs_recovery: bool
    started_at_utc: str
    updated_at_utc: str


class RecoveryStore:
    """Atomically read and write `data/recovery.json`."""

    def __init__(self, path: Path) -> None:
        self._path = path

    def load(self) -> RecoveryRecord | None:
        """Return the recovery record when present."""
        if not self._path.exists():
            return None
        payload: dict[str, Any] = json.loads(self._path.read_text(encoding="utf-8"))
        payload["initial_offsets"] = {
            int(core_id): int(offset) for core_id, offset in payload["initial_offsets"].items()
        }
        return RecoveryRecord(**payload)

    def save(self, record: RecoveryRecord) -> None:
        """Write a recovery record using atomic replacement."""
        self._path.parent.mkdir(parents=True, exist_ok=True)
        temporary = self._path.with_suffix(".tmp")
        temporary.write_text(
            json.dumps(asdict(record), indent=2, sort_keys=True) + "\n",
            encoding="utf-8",
        )
        os.replace(temporary, self._path)

    def mark_restored(self, record: RecoveryRecord) -> RecoveryRecord:
        """Persist and return a copy marked as no longer needing recovery."""
        restored = RecoveryRecord(
            session_id=record.session_id,
            cpu_model=record.cpu_model,
            initial_offsets=record.initial_offsets,
            state="restored_zero",
            current_core=None,
            current_candidate_offset=None,
            needs_recovery=False,
            started_at_utc=record.started_at_utc,
            updated_at_utc=datetime.now(UTC).isoformat(),
        )
        self.save(restored)
        return restored
