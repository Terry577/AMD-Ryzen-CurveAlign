"""Table model for per-core live and final alignment results."""

from __future__ import annotations

from typing import Any

from PySide6.QtCore import (
    QAbstractTableModel,
    QModelIndex,
    QPersistentModelIndex,
    Qt,
)
from PySide6.QtGui import QColor

_INVALID_INDEX = QModelIndex()


class CoreTableModel(QAbstractTableModel):
    """Compact mutable table updated only through GUI-thread slots."""

    COLUMNS = (
        ("rank", "Rank"),
        ("core", "Core"),
        ("type", "Type"),
        ("current_co", "Current CO"),
        ("testing_co", "Testing CO"),
        ("voltage", "Measured Voltage"),
        ("reference", "Reference Voltage"),
        ("delta", "Delta"),
        ("result_co", "Result CO"),
        ("status", "Status"),
    )

    def __init__(self) -> None:
        super().__init__()
        self._rows: list[dict[str, Any]] = []

    def initialize_ranking(self, ranking: list[int]) -> None:
        self.beginResetModel()
        self._rows = [
            {
                "rank": rank,
                "core": core_id,
                "type": "Gold" if rank == 1 else "Silver" if rank == 2 else "Normal",
                "current_co": 0,
                "testing_co": "—",
                "voltage": "—",
                "reference": "—",
                "delta": "—",
                "result_co": "—",
                "status": "Waiting",
            }
            for rank, core_id in enumerate(ranking, start=1)
        ]
        self.endResetModel()

    def rowCount(
        self,
        _parent: QModelIndex | QPersistentModelIndex = _INVALID_INDEX,
    ) -> int:
        return len(self._rows)

    def columnCount(
        self,
        _parent: QModelIndex | QPersistentModelIndex = _INVALID_INDEX,
    ) -> int:
        return len(self.COLUMNS)

    def data(
        self,
        index: QModelIndex | QPersistentModelIndex,
        role: int = Qt.ItemDataRole.DisplayRole,
    ) -> Any:
        if not index.isValid():
            return None
        row = self._rows[index.row()]
        key = self.COLUMNS[index.column()][0]
        if role == Qt.ItemDataRole.DisplayRole:
            return row[key]
        if role == Qt.ItemDataRole.ForegroundRole:
            status = str(row["status"])
            if status in {"Matched", "Nearest", "Completed"}:
                return QColor("#55d187")
            if status in {"Testing", "Restoring"}:
                return QColor("#65a9ff")
            if status in {"Limit Reached", "Stopped"}:
                return QColor("#f0ad4e")
            if status == "Failed":
                return QColor("#ff6b6b")
            return QColor("#9ba7b4")
        if role == Qt.ItemDataRole.TextAlignmentRole:
            return int(Qt.AlignmentFlag.AlignCenter)
        return None

    def headerData(
        self,
        section: int,
        orientation: Qt.Orientation,
        role: int = Qt.ItemDataRole.DisplayRole,
    ) -> Any:
        if role != Qt.ItemDataRole.DisplayRole:
            return None
        if orientation == Qt.Orientation.Horizontal:
            return self.COLUMNS[section][1]
        return str(section + 1)

    def mark_testing(self, core_id: int, offset: int) -> None:
        row = self._row_for_core(core_id)
        row["current_co"] = offset
        row["testing_co"] = offset
        row["status"] = "Testing"
        self._emit_row(row)

    def set_current_offsets(self, offsets: list[int]) -> None:
        """Update current CO values in physical-core ID order."""
        by_core = {core_id: offset for core_id, offset in enumerate(offsets)}
        for row in self._rows:
            if row["core"] in by_core:
                row["current_co"] = by_core[row["core"]]
        if self._rows:
            self.dataChanged.emit(
                self.index(0, 0),
                self.index(len(self._rows) - 1, len(self.COLUMNS) - 1),
            )

    def update_voltage(self, core_id: int, voltage: float, reference: float) -> None:
        row = self._row_for_core(core_id)
        row["voltage"] = f"{voltage:.4f} V"
        if reference > 0:
            row["reference"] = f"{reference:.4f} V"
            row["delta"] = f"{(voltage - reference) * 1000:+.1f} mV"
        self._emit_row(row)

    def complete_core(self, core_id: int, offset: int, status: str) -> None:
        row = self._row_for_core(core_id)
        row["current_co"] = 0
        row["result_co"] = offset
        row["status"] = {
            "matched": "Matched",
            "nearest_match": "Nearest",
            "limit_reached": "Limit Reached",
            "cancelled": "Stopped",
        }.get(status, status.replace("_", " ").title())
        self._emit_row(row)

    def mark_all(self, status: str) -> None:
        if not self._rows:
            return
        for row in self._rows:
            if row["status"] in {"Waiting", "Testing"}:
                row["status"] = status
        self.dataChanged.emit(
            self.index(0, 0),
            self.index(len(self._rows) - 1, len(self.COLUMNS) - 1),
        )

    def _row_for_core(self, core_id: int) -> dict[str, Any]:
        for row in self._rows:
            if row["core"] == core_id:
                return row
        raise KeyError(f"unknown physical core {core_id}")

    def _emit_row(self, row: dict[str, Any]) -> None:
        index = self._rows.index(row)
        self.dataChanged.emit(
            self.index(index, 0),
            self.index(index, len(self.COLUMNS) - 1),
        )
