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
        ("rank", "排名"),
        ("core", "核心"),
        ("type", "类型"),
        ("current_co", "当前 CO"),
        ("testing_co", "测试 CO"),
        ("voltage", "测量电压"),
        ("reference", "参考电压"),
        ("delta", "电压差"),
        ("result_co", "结果 CO"),
        ("status", "状态"),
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
                "base_type": ("金核心" if rank == 1 else "银核心" if rank == 2 else "普通"),
                "type": "金核心" if rank == 1 else "银核心" if rank == 2 else "普通",
                "current_co": 0,
                "testing_co": "—",
                "voltage": "—",
                "voltage_value": None,
                "reference": "—",
                "delta": "—",
                "result_co": "—",
                "status": "等待",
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
            if status in {"已匹配", "最接近", "已完成"}:
                return QColor("#55d187")
            if status in {"测试中", "基线完成", "恢复中"}:
                return QColor("#65a9ff")
            if status in {"达到下限", "已停止"}:
                return QColor("#f0ad4e")
            if status == "失败":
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
        row["status"] = "测试中"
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
        row["voltage_value"] = voltage
        row["voltage"] = f"{voltage:.4f} V"
        if reference > 0:
            row["reference"] = f"{reference:.4f} V"
            row["delta"] = f"{(voltage - reference) * 1000:+.1f} mV"
        self._emit_row(row)

    def complete_baseline(self, core_id: int, voltage: float) -> None:
        """Show the completed CO=0 baseline before reference selection."""
        row = self._row_for_core(core_id)
        row["current_co"] = 0
        row["testing_co"] = 0
        row["voltage_value"] = voltage
        row["voltage"] = f"{voltage:.4f} V"
        row["status"] = "基线完成"
        self._emit_row(row)

    def mark_reference_core(self, core_id: int, reference: float) -> None:
        """Preserve quality labels while marking the measured voltage reference."""
        for row in self._rows:
            row["type"] = row["base_type"]
            if row["core"] == core_id:
                row["type"] = f"{row['base_type']} · 参考"
            row["reference"] = f"{reference:.4f} V"
            voltage = row["voltage_value"]
            if isinstance(voltage, float):
                row["delta"] = f"{(voltage - reference) * 1000:+.1f} mV"
        if self._rows:
            self.dataChanged.emit(
                self.index(0, 0),
                self.index(len(self._rows) - 1, len(self.COLUMNS) - 1),
            )

    def complete_core(self, core_id: int, offset: int, status: str) -> None:
        row = self._row_for_core(core_id)
        row["current_co"] = 0
        row["result_co"] = offset
        row["status"] = {
            "matched": "已匹配",
            "nearest_match": "最接近",
            "limit_reached": "达到下限",
            "measurement_unstable": "测量不稳定",
            "sensor_failure": "传感器失败",
            "cancelled": "已停止",
            "failed": "失败",
        }.get(status, status)
        self._emit_row(row)

    def mark_all(self, status: str) -> None:
        if not self._rows:
            return
        for row in self._rows:
            if row["status"] in {"等待", "测试中", "基线完成"}:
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
