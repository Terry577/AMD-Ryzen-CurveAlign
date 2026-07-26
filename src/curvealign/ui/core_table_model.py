"""Table model for per-core live and final alignment results."""

from __future__ import annotations

from collections.abc import Mapping
from typing import Any

from PySide6.QtCore import (
    QAbstractTableModel,
    QModelIndex,
    QPersistentModelIndex,
    Qt,
)
from PySide6.QtGui import QColor

from curvealign.domain.models import VoltageProfileResult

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
        self._profile_columns: list[tuple[str, str]] = []
        self._show_result_co = True

    def initialize_ranking(self, ranking: list[int]) -> None:
        self._initialize_rows(ranking, quality_known=True)

    def initialize_unranked(self, core_ids: list[int]) -> None:
        """Show detected cores without implying an unmeasured quality ranking."""
        self._initialize_rows(core_ids, quality_known=False)

    def _initialize_rows(self, core_ids: list[int], *, quality_known: bool) -> None:
        self.beginResetModel()
        self._profile_columns = []
        self._show_result_co = True
        self._rows = [
            {
                "rank": rank,
                "core": core_id,
                "base_type": (
                    "金核心"
                    if quality_known and rank == 1
                    else "银核心"
                    if quality_known and rank == 2
                    else "普通"
                    if quality_known
                    else "待测"
                ),
                "type": (
                    "金核心"
                    if quality_known and rank == 1
                    else "银核心"
                    if quality_known and rank == 2
                    else "普通"
                    if quality_known
                    else "待测"
                ),
                "current_co": 0,
                "testing_co": "—",
                "voltage": "—",
                "voltage_value": None,
                "reference": "—",
                "delta": "—",
                "result_co": "—",
                "status": "等待",
                "profiles": {},
            }
            for rank, core_id in enumerate(core_ids, start=1)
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
        return len(self._columns())

    def data(
        self,
        index: QModelIndex | QPersistentModelIndex,
        role: int = Qt.ItemDataRole.DisplayRole,
    ) -> Any:
        if not index.isValid():
            return None
        row = self._rows[index.row()]
        key = self._columns()[index.column()][0]
        if role == Qt.ItemDataRole.DisplayRole:
            if key.startswith("profile:"):
                return row["profiles"].get(key, "—")
            return row[key]
        if role == Qt.ItemDataRole.UserRole:
            if key.startswith("profile:"):
                return row["profiles"].get(key, 0)
            return row[key]
        if role == Qt.ItemDataRole.ForegroundRole:
            return QColor("#111111")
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
            return self._columns()[section][1]
        return str(section + 1)

    def mark_testing(self, core_id: int, offset: int, status: str = "测试中") -> None:
        row = self._row_for_core(core_id)
        row["testing_co"] = offset
        row["status"] = status
        self._emit_row(row)

    def set_current_offsets(self, offsets: Mapping[int, int]) -> None:
        """Display the complete CO layout that hardware just verified."""
        for row in self._rows:
            if row["core"] in offsets:
                row["current_co"] = offsets[row["core"]]
        if self._rows:
            self.dataChanged.emit(
                self.index(0, 0),
                self.index(len(self._rows) - 1, self.columnCount() - 1),
            )

    def set_all_current_offsets(self, offset: int) -> None:
        self.set_current_offsets({int(row["core"]): offset for row in self._rows})

    def begin_voltage_profile(self, target_voltage_v: float) -> None:
        """Replace stale alignment measurements with one target for every row."""
        reference = f"{target_voltage_v:.4f} V"
        for row in self._rows:
            row["testing_co"] = "—"
            row["voltage"] = "—"
            row["voltage_value"] = None
            row["reference"] = reference
            row["delta"] = "—"
        if self._rows:
            self.dataChanged.emit(
                self.index(0, 0),
                self.index(len(self._rows) - 1, self.columnCount() - 1),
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

    def apply_measured_ranking(self, ranking: list[int]) -> None:
        """Reorder existing rows while preserving their measured baseline data."""
        if len(ranking) != len(self._rows) or set(ranking) != {
            int(row["core"]) for row in self._rows
        }:
            raise ValueError("measured ranking must contain every displayed core")
        by_core = {int(row["core"]): row for row in self._rows}
        self.beginResetModel()
        self._rows = [by_core[core_id] for core_id in ranking]
        for rank, row in enumerate(self._rows, start=1):
            base_type = "实测金核心" if rank == 1 else "实测银核心" if rank == 2 else "普通"
            row["rank"] = rank
            row["base_type"] = base_type
            row["type"] = base_type
        self.endResetModel()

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
                self.index(len(self._rows) - 1, self.columnCount() - 1),
            )

    def add_voltage_profile(self, profile: VoltageProfileResult) -> None:
        """Append one CO profile column immediately before the status column."""
        key = f"profile:{len(self._profile_columns)}"
        label = (
            f"{profile.target_voltage_v:.4f}V 默认 CO"
            if profile.is_default_profile
            else f"{profile.target_voltage_v:.2f}V"
        )
        by_core = {result.physical_core_id: result for result in profile.results}
        if profile.is_default_profile and self._show_result_co:
            self.beginResetModel()
            self._show_result_co = False
            self._profile_columns.append((key, label))
            for row in self._rows:
                result = by_core.get(int(row["core"]))
                row["profiles"][key] = result.offset if result is not None else "—"
            self.endResetModel()
            return

        insert_at = self.columnCount() - 1
        self.beginInsertColumns(_INVALID_INDEX, insert_at, insert_at)
        self._profile_columns.append((key, label))
        for row in self._rows:
            result = by_core.get(int(row["core"]))
            row["profiles"][key] = result.offset if result is not None else "—"
        self.endInsertColumns()

    def complete_core(
        self,
        core_id: int,
        offset: int,
        status: str,
        measured_voltage_v: float,
        reference_voltage_v: float,
    ) -> None:
        row = self._row_for_core(core_id)
        row["testing_co"] = offset
        row["voltage_value"] = measured_voltage_v
        row["voltage"] = f"{measured_voltage_v:.4f} V"
        row["reference"] = f"{reference_voltage_v:.4f} V"
        row["delta"] = f"{(measured_voltage_v - reference_voltage_v) * 1000:+.1f} mV"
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
            self.index(len(self._rows) - 1, self.columnCount() - 1),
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
            self.index(index, self.columnCount() - 1),
        )

    def _columns(self) -> tuple[tuple[str, str], ...]:
        base_columns = tuple(
            column
            for column in self.COLUMNS[:-1]
            if self._show_result_co or column[0] != "result_co"
        )
        return base_columns + tuple(self._profile_columns) + self.COLUMNS[-1:]
