"""Parsers for the documented ryzen-smu-cli 0.1.x read-only output."""

import re

from curvealign.algorithm.limits import validate_co_offset
from curvealign.domain.errors import BackendError

_CORE_STATUS_RE = re.compile(r"^\s*Core\s+(?P<core>\d+)\s*:\s*(?P<status>Enabled|Disabled)\s*$")


def parse_offsets_terse(stdout: str) -> list[int]:
    """Parse the header plus comma-separated offsets from `--get-offsets-terse`."""
    lines = [line.strip() for line in stdout.splitlines() if line.strip()]
    try:
        header_index = lines.index("Current PBO offsets:")
    except ValueError as exc:
        raise BackendError("missing 'Current PBO offsets:' header") from exc
    if header_index + 1 >= len(lines):
        raise BackendError("missing terse offset values")
    raw_values = lines[header_index + 1].split(",")
    if not raw_values or any(not value.strip() for value in raw_values):
        raise BackendError("malformed terse offset list")
    try:
        return [validate_co_offset(int(value)) for value in raw_values]
    except ValueError as exc:
        raise BackendError("invalid offset in terse response") from exc


def parse_core_statuses(stdout: str) -> dict[int, bool]:
    """Parse `Core N: Enabled|Disabled` lines, rejecting duplicates and noise-only data."""
    statuses: dict[int, bool] = {}
    for line in stdout.splitlines():
        match = _CORE_STATUS_RE.match(line)
        if match is None:
            continue
        core_id = int(match.group("core"))
        if core_id in statuses:
            raise BackendError(f"duplicate status for core {core_id}")
        statuses[core_id] = match.group("status") == "Enabled"
    if not statuses:
        raise BackendError("no core status lines found")
    expected_ids = set(range(max(statuses) + 1))
    if set(statuses) != expected_ids:
        raise BackendError("core status identifiers are not contiguous from zero")
    return statuses
