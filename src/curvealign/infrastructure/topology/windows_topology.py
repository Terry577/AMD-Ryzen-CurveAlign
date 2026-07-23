"""Validation helpers for Windows physical/logical CPU topology observations."""

from collections.abc import Mapping, Sequence

from curvealign.domain.models import CoreTopology


def build_core_topology(rows: Mapping[int, Sequence[int]]) -> CoreTopology:
    """Build a topology only when all physical and logical identifiers are unambiguous."""
    if not rows:
        raise ValueError("topology must contain at least one physical core")
    physical_ids = set(rows)
    if physical_ids != set(range(len(physical_ids))):
        raise ValueError("physical core identifiers must be contiguous from zero")
    normalized: dict[int, tuple[int, ...]] = {}
    seen_logical: set[int] = set()
    for physical_id in sorted(rows):
        logical_ids = tuple(sorted(rows[physical_id]))
        if not logical_ids or len(set(logical_ids)) != len(logical_ids):
            raise ValueError(f"physical core {physical_id} has invalid logical CPU ids")
        if any(
            isinstance(logical_id, bool) or not isinstance(logical_id, int) or logical_id < 0
            for logical_id in logical_ids
        ):
            raise ValueError(f"physical core {physical_id} has invalid logical CPU ids")
        overlap = seen_logical.intersection(logical_ids)
        if overlap:
            raise ValueError(f"logical CPU ids appear in multiple physical cores: {overlap}")
        seen_logical.update(logical_ids)
        normalized[physical_id] = logical_ids
    return CoreTopology(physical_to_logical=normalized)
