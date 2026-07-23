"""Centralized immutable Curve Optimizer limits."""

from collections.abc import Iterator, Mapping

from curvealign.config.defaults import MAX_CO_OFFSET, MIN_CO_OFFSET, OFFSET_STEP
from curvealign.domain.errors import OffsetOutOfRangeError


def validate_co_offset(offset: int) -> int:
    """Return a valid signed CO offset or raise without clamping it."""
    if isinstance(offset, bool) or not isinstance(offset, int):
        raise OffsetOutOfRangeError(f"CO offset must be an integer, got {offset!r}")
    if not MIN_CO_OFFSET <= offset <= MAX_CO_OFFSET:
        raise OffsetOutOfRangeError(
            f"CO offset {offset} is outside [{MIN_CO_OFFSET}, {MAX_CO_OFFSET}]"
        )
    return offset


def validate_offsets(offsets: Mapping[int, int]) -> dict[int, int]:
    """Validate a physical-core offset mapping and return a plain copy."""
    if not offsets:
        raise OffsetOutOfRangeError("at least one core offset is required")
    validated: dict[int, int] = {}
    for core_id, offset in offsets.items():
        if isinstance(core_id, bool) or not isinstance(core_id, int) or core_id < 0:
            raise OffsetOutOfRangeError(f"invalid physical core id {core_id!r}")
        validated[core_id] = validate_co_offset(offset)
    return validated


def candidate_offsets() -> Iterator[int]:
    """Yield the fixed v0.1 linear search sequence from 0 through -50."""
    yield from range(MAX_CO_OFFSET, MIN_CO_OFFSET - 1, OFFSET_STEP)
