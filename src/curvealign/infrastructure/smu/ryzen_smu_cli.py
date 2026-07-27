"""Read-only probe and explicitly gated hardware backend for ryzen-smu-cli."""

import subprocess
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path

from curvealign.algorithm.limits import (
    validate_co_offset,
    validate_fmax_mhz,
    validate_offsets,
)
from curvealign.domain.errors import BackendError
from curvealign.domain.models import CoreTopology
from curvealign.infrastructure.processes import hidden_window_subprocess_kwargs
from curvealign.infrastructure.smu.parser import (
    parse_core_statuses,
    parse_fmax,
    parse_legacy_core_statuses,
    parse_legacy_offsets_terse,
    parse_offsets_terse,
)


@dataclass(frozen=True)
class CommandResult:
    """Captured result from one successful CLI invocation."""

    arguments: tuple[str, ...]
    stdout: str
    stderr: str


class RyzenSmuCliReader:
    """Expose the read-only commands used by CurveAlign."""

    def __init__(
        self,
        executable_path: Path,
        *,
        timeout_seconds: float = 10.0,
        legacy_output: bool = False,
    ) -> None:
        path = executable_path.expanduser().resolve()
        if not path.is_file():
            raise BackendError(f"ryzen-smu-cli executable not found: {path}")
        if path.suffix.casefold() != ".exe":
            raise BackendError("ryzen-smu-cli path must identify an .exe file")
        if timeout_seconds <= 0:
            raise ValueError("timeout_seconds must be positive")
        self._executable_path = path
        self._timeout_seconds = timeout_seconds
        self._legacy_output = legacy_output

    @property
    def executable_path(self) -> Path:
        """Return the resolved executable path."""
        return self._executable_path

    def version(self) -> CommandResult:
        """Run `--version`."""
        return self._run_read_only("--version")

    def offsets(self) -> tuple[list[int], CommandResult]:
        """Read and parse enabled-core offsets."""
        result = self._run_read_only("--get-offsets-terse")
        parser = parse_legacy_offsets_terse if self._legacy_output else parse_offsets_terse
        return parser(result.stdout), result

    def enabled_cores(self) -> tuple[dict[int, bool], CommandResult]:
        """Read and parse the runtime enabled status reported by the CLI."""
        result = self._run_read_only("--get-enabled-cores")
        parser = parse_legacy_core_statuses if self._legacy_output else parse_core_statuses
        return parser(result.stdout), result

    def physical_cores(self) -> tuple[dict[int, bool], CommandResult]:
        """Read and parse physical fused-core status."""
        result = self._run_read_only("--get-physical-cores")
        parser = parse_legacy_core_statuses if self._legacy_output else parse_core_statuses
        return parser(result.stdout), result

    def fmax(self) -> tuple[int, CommandResult]:
        """Read and parse the current maximum-frequency limit."""
        result = self._run_read_only("--get-fmax")
        return parse_fmax(result.stdout), result

    def _run_read_only(self, option: str) -> CommandResult:
        allowed = {
            "--version",
            "--get-offsets-terse",
            "--get-enabled-cores",
            "--get-physical-cores",
            "--get-fmax",
        }
        if option not in allowed:
            raise BackendError(f"round-one probe forbids CLI option {option!r}")
        arguments = (str(self._executable_path), option)
        try:
            completed = subprocess.run(
                list(arguments),
                check=True,
                capture_output=True,
                text=True,
                timeout=self._timeout_seconds,
                shell=False,
                **hidden_window_subprocess_kwargs(),
            )
        except subprocess.TimeoutExpired as exc:
            raise BackendError(
                f"ryzen-smu-cli timed out after {self._timeout_seconds:.1f} seconds"
            ) from exc
        except subprocess.CalledProcessError as exc:
            stderr = (exc.stderr or "").strip()
            raise BackendError(
                f"ryzen-smu-cli exited with code {exc.returncode}: {stderr}"
            ) from exc
        except OSError as exc:
            raise BackendError(f"could not execute ryzen-smu-cli: {exc}") from exc
        return CommandResult(
            arguments=arguments,
            stdout=completed.stdout,
            stderr=completed.stderr,
        )


class RyzenSmuCliBackend:
    """Read and write complete per-core CO layouts behind an explicit hardware gate."""

    def __init__(
        self,
        executable_path: Path,
        topology: CoreTopology,
        *,
        hardware_writes_enabled: bool,
        timeout_seconds: float = 10.0,
        legacy_output: bool = False,
        command_logger: Callable[[CommandResult], None] | None = None,
    ) -> None:
        self._reader = RyzenSmuCliReader(
            executable_path,
            timeout_seconds=timeout_seconds,
            legacy_output=legacy_output,
        )
        self._topology = topology
        self._writes_enabled = hardware_writes_enabled
        self._timeout_seconds = timeout_seconds
        self._command_logger = command_logger

    @property
    def executable_path(self) -> Path:
        """Return the resolved CLI executable path."""
        return self._reader.executable_path

    def get_offsets(self) -> dict[int, int]:
        """Read enabled-core offsets and map them to sorted physical core IDs."""
        values, result = self._reader.offsets()
        self._log(result)
        core_ids = self._topology.physical_core_ids
        if len(values) != len(core_ids):
            raise BackendError(
                f"ryzen-smu-cli returned {len(values)} offsets for {len(core_ids)} cores"
            )
        return dict(zip(core_ids, values, strict=True))

    def set_offsets(self, offsets: dict[int, int]) -> None:
        """Apply one complete validated layout using `--offset`."""
        if not self._writes_enabled:
            raise BackendError("hardware writes are disabled")
        validated = validate_offsets(offsets)
        expected_ids = set(self._topology.physical_core_ids)
        if set(validated) != expected_ids:
            raise BackendError("hardware writes require a complete physical-core layout")
        specification = ",".join(
            f"{core_id}:{validated[core_id]}" for core_id in self._topology.physical_core_ids
        )
        self._run_write("--offset", specification)

    def set_all_offsets(self, offset: int) -> None:
        """Apply one validated offset to every enabled physical core."""
        value = validate_co_offset(offset)
        self.set_offsets(dict.fromkeys(self._topology.physical_core_ids, value))

    def verify_offsets(self, expected: dict[int, int]) -> None:
        """Read back offsets and reject any mismatch."""
        validated = validate_offsets(expected)
        actual = self.get_offsets()
        mismatches = {
            core_id: {"expected": value, "actual": actual.get(core_id)}
            for core_id, value in validated.items()
            if actual.get(core_id) != value
        }
        if mismatches:
            raise BackendError(f"CO read-back verification failed: {mismatches}")

    def get_enabled_core_mapping(self) -> CoreTopology:
        """Return the Windows-native topology supplied at construction."""
        return self._topology

    def get_fmax(self) -> int:
        """Read the current all-core maximum-frequency limit."""
        value, result = self._reader.fmax()
        self._log(result)
        return value

    def set_fmax(self, megahertz: int) -> None:
        """Apply one validated maximum-frequency limit."""
        if not self._writes_enabled:
            raise BackendError("hardware writes are disabled")
        self._run_write("--set-fmax", str(validate_fmax_mhz(megahertz)))

    def _run_write(self, option: str, value: str) -> CommandResult:
        if option not in {"--offset", "--set-fmax"}:
            raise BackendError(f"unsupported write option {option!r}")
        arguments = (str(self.executable_path), option, value)
        try:
            completed = subprocess.run(
                list(arguments),
                check=True,
                capture_output=True,
                text=True,
                timeout=self._timeout_seconds,
                shell=False,
                **hidden_window_subprocess_kwargs(),
            )
        except subprocess.TimeoutExpired as exc:
            raise BackendError(
                f"ryzen-smu-cli write timed out after {self._timeout_seconds:.1f} seconds"
            ) from exc
        except subprocess.CalledProcessError as exc:
            stderr = (exc.stderr or "").strip()
            raise BackendError(
                f"ryzen-smu-cli write exited with code {exc.returncode}: {stderr}"
            ) from exc
        except OSError as exc:
            raise BackendError(f"could not execute ryzen-smu-cli write: {exc}") from exc
        result = CommandResult(arguments, completed.stdout, completed.stderr)
        self._log(result)
        return result

    def _log(self, result: CommandResult) -> None:
        if self._command_logger is not None:
            self._command_logger(result)
