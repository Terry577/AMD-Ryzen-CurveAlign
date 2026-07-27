"""Parsers for the pinned Arca ryzen-smu-cli 0.3.0 read-only output."""

import re

from curvealign.algorithm.limits import validate_co_offset, validate_fmax_mhz
from curvealign.domain.errors import BackendError

_CORE_STATUS_RE = re.compile(
    r"^\s*Physical\s+core\s+(?P<core>\d+)\s*:\s*"
    r"(?P<status>Enabled|Disabled)"
    r"(?:\s+\(enabled\s+core\s+(?P<enabled>\d+)\))?\s*$"
)
_LEGACY_CORE_STATUS_RE = re.compile(
    r"^\s*Core\s+(?P<core>\d+)\s*:\s*(?P<status>Enabled|Disabled)\s*$"
)
_FMAX_RE = re.compile(r"^\s*Current\s+FMax:\s*(?P<mhz>\d+)\s+MHz\.\s*$")


def parse_offsets_terse(stdout: str) -> list[int]:
    """Parse the single comma-separated line from `--get-offsets-terse`."""
    lines = [line.strip() for line in stdout.splitlines() if line.strip()]
    if len(lines) != 1:
        raise BackendError("terse offset response must contain exactly one CSV line")
    raw_values = lines[0].split(",")
    if not raw_values or any(not value.strip() for value in raw_values):
        raise BackendError("malformed terse offset list")
    try:
        return [validate_co_offset(int(value)) for value in raw_values]
    except ValueError as exc:
        raise BackendError("invalid offset in terse response") from exc


def parse_legacy_offsets_terse(stdout: str) -> list[int]:
    """Parse the heading plus CSV emitted by rawhide ryzen-smu-cli v0.1.3."""
    lines = [line.strip() for line in stdout.splitlines() if line.strip()]
    if lines.count("Current PBO offsets:") != 1:
        raise BackendError("legacy offset response must contain one PBO offsets heading")
    header_index = lines.index("Current PBO offsets:")
    if header_index + 1 >= len(lines):
        raise BackendError("legacy offset response is missing CSV values")
    raw_values = lines[header_index + 1].split(",")
    if not raw_values or any(not value.strip() for value in raw_values):
        raise BackendError("malformed legacy offset list")
    try:
        return [validate_co_offset(int(value)) for value in raw_values]
    except ValueError as exc:
        raise BackendError("invalid offset in legacy response") from exc


def parse_fmax(stdout: str) -> int:
    """Parse the canonical `Current FMax: N MHz.` response."""
    lines = [line for line in stdout.splitlines() if line.strip()]
    if len(lines) != 1:
        raise BackendError("FMax response must contain exactly one line")
    match = _FMAX_RE.match(lines[0])
    if match is None:
        raise BackendError("malformed FMax response")
    try:
        return validate_fmax_mhz(int(match.group("mhz")))
    except ValueError as exc:
        raise BackendError(f"invalid FMax response: {exc}") from exc


def parse_core_statuses(stdout: str) -> dict[int, bool]:
    """Parse physical-slot status lines, rejecting duplicates and gaps."""
    statuses: dict[int, bool] = {}
    enabled_indices: dict[int, int] = {}
    unmapped_enabled_cores: set[int] = set()
    for line in stdout.splitlines():
        match = _CORE_STATUS_RE.match(line)
        if match is None:
            continue
        core_id = int(match.group("core"))
        if core_id in statuses:
            raise BackendError(f"duplicate status for core {core_id}")
        enabled = match.group("status") == "Enabled"
        statuses[core_id] = enabled
        mapped_index = match.group("enabled")
        if mapped_index is not None:
            if not enabled:
                raise BackendError(f"disabled physical core {core_id} has an enabled-core mapping")
            enabled_core_id = int(mapped_index)
            if enabled_core_id in enabled_indices:
                raise BackendError(f"duplicate enabled-core mapping {enabled_core_id}")
            enabled_indices[enabled_core_id] = core_id
        elif enabled:
            unmapped_enabled_cores.add(core_id)
    if not statuses:
        raise BackendError("no core status lines found")
    expected_ids = set(range(max(statuses) + 1))
    if set(statuses) != expected_ids:
        raise BackendError("core status identifiers are not contiguous from zero")
    if enabled_indices:
        if unmapped_enabled_cores:
            raise BackendError("enabled-core mapping is incomplete")
        expected_enabled_ids = set(range(len(enabled_indices)))
        if set(enabled_indices) != expected_enabled_ids:
            raise BackendError("enabled-core identifiers are not contiguous from zero")
    return statuses


def parse_legacy_core_statuses(stdout: str) -> dict[int, bool]:
    """Parse `Core N` status lines emitted by rawhide ryzen-smu-cli v0.1.3."""
    statuses: dict[int, bool] = {}
    for line in stdout.splitlines():
        match = _LEGACY_CORE_STATUS_RE.match(line)
        if match is None:
            continue
        core_id = int(match.group("core"))
        if core_id in statuses:
            raise BackendError(f"duplicate legacy status for core {core_id}")
        statuses[core_id] = match.group("status") == "Enabled"
    if not statuses:
        raise BackendError("no legacy core status lines found")
    expected_ids = set(range(max(statuses) + 1))
    if set(statuses) != expected_ids:
        raise BackendError("legacy core status identifiers are not contiguous from zero")
    return statuses
