"""Small application services shared by the worker and hardware smoke test."""

from __future__ import annotations

import time
from dataclasses import dataclass

from curvealign.algorithm.limits import validate_fmax_mhz, validate_offsets
from curvealign.domain.errors import BackendError
from curvealign.domain.protocols import CurveOptimizerBackend, FrequencyLimitBackend


@dataclass(frozen=True)
class RestoreResult:
    """Outcome of the mandatory all-core CO=0 restoration."""

    success: bool
    attempts: int
    offsets: dict[int, int]
    error: str | None = None


@dataclass(frozen=True)
class SmokeTestResult:
    """Read-only-before/write-zero/write-zero hardware smoke-test result."""

    initial_offsets: dict[int, int]
    first_restore: RestoreResult
    final_restore: RestoreResult


@dataclass(frozen=True)
class FmaxRestoreResult:
    """Outcome of restoring and verifying the saved FMax limit."""

    success: bool
    attempts: int
    megahertz: int | None
    error: str | None = None


def restore_all_cores_to_zero(
    backend: CurveOptimizerBackend,
    *,
    maximum_attempts: int = 2,
) -> RestoreResult:
    """Write, read back, and verify CO=0 on every core, retrying once by default."""
    if maximum_attempts < 1:
        raise ValueError("maximum_attempts must be at least one")
    topology = backend.get_enabled_core_mapping()
    expected = dict.fromkeys(topology.physical_core_ids, 0)
    last_error: Exception | None = None
    for attempt in range(1, maximum_attempts + 1):
        try:
            backend.set_all_offsets(0)
            backend.verify_offsets(expected)
            actual = validate_offsets(backend.get_offsets())
            if actual != expected:
                raise BackendError(
                    f"all-core zero verification returned unexpected offsets: {actual}"
                )
            return RestoreResult(True, attempt, actual)
        except Exception as exc:
            last_error = exc
    try:
        actual = validate_offsets(backend.get_offsets())
    except Exception:
        actual = {}
    return RestoreResult(False, maximum_attempts, actual, str(last_error))


def restore_fmax(
    backend: FrequencyLimitBackend,
    original_mhz: int,
    *,
    maximum_attempts: int = 2,
) -> FmaxRestoreResult:
    """Restore and read back the saved FMax, retrying once by default."""
    expected = validate_fmax_mhz(original_mhz)
    if maximum_attempts < 1:
        raise ValueError("maximum_attempts must be at least one")
    last_error: Exception | None = None
    for attempt in range(1, maximum_attempts + 1):
        try:
            backend.set_fmax(expected)
            actual = validate_fmax_mhz(backend.get_fmax())
            if actual != expected:
                raise BackendError(
                    f"FMax restoration expected {expected} MHz but read {actual} MHz"
                )
            return FmaxRestoreResult(True, attempt, actual)
        except Exception as exc:
            last_error = exc
    try:
        last_actual: int | None = validate_fmax_mhz(backend.get_fmax())
    except Exception:
        last_actual = None
    return FmaxRestoreResult(False, maximum_attempts, last_actual, str(last_error))


def run_hardware_smoke_test(
    backend: CurveOptimizerBackend,
    *,
    hold_seconds: float = 2.0,
) -> SmokeTestResult:
    """Perform the explicit zero-only hardware smoke test."""
    if hold_seconds < 0:
        raise ValueError("hold_seconds cannot be negative")
    initial = validate_offsets(backend.get_offsets())
    first = restore_all_cores_to_zero(backend)
    if not first.success:
        raise BackendError(f"initial smoke-test restoration failed: {first.error}")
    time.sleep(hold_seconds)
    final = restore_all_cores_to_zero(backend)
    if not final.success:
        raise BackendError(f"final smoke-test restoration failed: {final.error}")
    return SmokeTestResult(initial, first, final)
