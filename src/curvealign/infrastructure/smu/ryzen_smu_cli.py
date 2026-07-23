"""Read-only subprocess adapter for ryzen-smu-cli."""

import subprocess
from dataclasses import dataclass
from pathlib import Path

from curvealign.domain.errors import BackendError
from curvealign.infrastructure.smu.parser import parse_core_statuses, parse_offsets_terse


@dataclass(frozen=True)
class CommandResult:
    """Captured result from one successful CLI invocation."""

    arguments: tuple[str, ...]
    stdout: str
    stderr: str


class RyzenSmuCliReader:
    """Expose only the four read-only commands authorized in development round one."""

    def __init__(self, executable_path: Path, *, timeout_seconds: float = 10.0) -> None:
        path = executable_path.expanduser().resolve()
        if not path.is_file():
            raise BackendError(f"ryzen-smu-cli executable not found: {path}")
        if path.suffix.casefold() != ".exe":
            raise BackendError("ryzen-smu-cli path must identify an .exe file")
        if timeout_seconds <= 0:
            raise ValueError("timeout_seconds must be positive")
        self._executable_path = path
        self._timeout_seconds = timeout_seconds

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
        return parse_offsets_terse(result.stdout), result

    def enabled_cores(self) -> tuple[dict[int, bool], CommandResult]:
        """Read and parse the runtime enabled status reported by the CLI."""
        result = self._run_read_only("--get-enabled-cores")
        return parse_core_statuses(result.stdout), result

    def physical_cores(self) -> tuple[dict[int, bool], CommandResult]:
        """Read and parse physical fused-core status."""
        result = self._run_read_only("--get-physical-cores")
        return parse_core_statuses(result.stdout), result

    def _run_read_only(self, option: str) -> CommandResult:
        allowed = {
            "--version",
            "--get-offsets-terse",
            "--get-enabled-cores",
            "--get-physical-cores",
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
