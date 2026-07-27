"""Centralized immutable Curve Optimizer limits."""

from collections.abc import Iterator, Mapping

from curvealign.config.defaults import (
    DEFAULT_SEARCH_MINIMUM_OFFSET,
    FMAX_STEP_MHZ,
    MAX_CO_OFFSET,
    MAX_FMAX_MHZ,
    MIN_CO_OFFSET,
    MIN_FMAX_MHZ,
    OFFSET_STEP,
)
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


def validate_fmax_mhz(megahertz: int) -> int:
    """Return an Arca-compatible FMax value without clamping it."""
    if isinstance(megahertz, bool) or not isinstance(megahertz, int):
        raise ValueError(f"FMax must be an integer MHz value, got {megahertz!r}")
    if not MIN_FMAX_MHZ <= megahertz <= MAX_FMAX_MHZ:
        raise ValueError(f"FMax {megahertz} MHz is outside [{MIN_FMAX_MHZ}, {MAX_FMAX_MHZ}]")
    if megahertz % FMAX_STEP_MHZ != 0:
        raise ValueError(f"FMax must use {FMAX_STEP_MHZ} MHz steps")
    return megahertz


def candidate_offsets(
    minimum_offset: int = DEFAULT_SEARCH_MINIMUM_OFFSET,
    *,
    start_offset: int = MAX_CO_OFFSET,
) -> Iterator[int]:
    """Yield a descending linear search from a validated start through the floor."""
    validated_minimum = validate_co_offset(minimum_offset)
    validated_start = validate_co_offset(start_offset)
    if validated_minimum >= 0:
        raise OffsetOutOfRangeError("CO search minimum must be a negative integer")
    if validated_start < validated_minimum:
        raise OffsetOutOfRangeError(
            f"CO search start {validated_start} is below minimum {validated_minimum}"
        )
    yield from range(validated_start, validated_minimum - 1, OFFSET_STEP)
