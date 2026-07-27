import subprocess
from pathlib import Path
from unittest.mock import patch

import pytest

from curvealign.domain.errors import BackendError
from curvealign.infrastructure.smu.ryzen_smu_cli import RyzenSmuCliReader


def make_executable(tmp_path: Path) -> Path:
    executable = tmp_path / "ryzen-smu-cli.exe"
    executable.write_bytes(b"placeholder")
    return executable


def test_reader_uses_absolute_allowlisted_shell_free_command(tmp_path: Path) -> None:
    executable = make_executable(tmp_path)
    completed = subprocess.CompletedProcess(
        args=[],
        returncode=0,
        stdout="0,-7\n",
        stderr="",
    )
    with patch("subprocess.run", return_value=completed) as run:
        offsets, _ = RyzenSmuCliReader(executable).offsets()
    assert offsets == [0, -7]
    arguments = run.call_args.args[0]
    assert Path(arguments[0]).is_absolute()
    assert arguments[1] == "--get-offsets-terse"
    assert run.call_args.kwargs["shell"] is False
    assert run.call_args.kwargs["timeout"] == 10.0
    assert "creationflags" in run.call_args.kwargs


def test_reader_selects_the_pinned_legacy_output_dialect(tmp_path: Path) -> None:
    completed = subprocess.CompletedProcess(
        args=[],
        returncode=0,
        stdout="Current PBO offsets:\n0,-7\n",
        stderr="",
    )
    with patch("subprocess.run", return_value=completed):
        offsets, _ = RyzenSmuCliReader(
            make_executable(tmp_path),
            legacy_output=True,
        ).offsets()
    assert offsets == [0, -7]


def test_reader_parses_allowlisted_fmax_command(tmp_path: Path) -> None:
    completed = subprocess.CompletedProcess(
        args=[],
        returncode=0,
        stdout="Current FMax: 5225 MHz.\n",
        stderr="",
    )
    with patch("subprocess.run", return_value=completed) as run:
        fmax, _ = RyzenSmuCliReader(make_executable(tmp_path)).fmax()
    assert fmax == 5225
    assert run.call_args.args[0][1:] == ["--get-fmax"]


def test_timeout_becomes_backend_error(tmp_path: Path) -> None:
    executable = make_executable(tmp_path)
    timeout = subprocess.TimeoutExpired(cmd="test", timeout=10)
    with patch("subprocess.run", side_effect=timeout):
        with pytest.raises(BackendError, match="timed out"):
            RyzenSmuCliReader(executable).version()


def test_nonzero_exit_includes_stderr(tmp_path: Path) -> None:
    executable = make_executable(tmp_path)
    failure = subprocess.CalledProcessError(3, ["test"], stderr="unsupported CPU")
    with patch("subprocess.run", side_effect=failure):
        with pytest.raises(BackendError, match="unsupported CPU"):
            RyzenSmuCliReader(executable).version()


def test_missing_executable_is_rejected(tmp_path: Path) -> None:
    with pytest.raises(BackendError, match="not found"):
        RyzenSmuCliReader(tmp_path / "missing.exe")


def test_private_runner_rejects_write_option(tmp_path: Path) -> None:
    reader = RyzenSmuCliReader(make_executable(tmp_path))
    with pytest.raises(BackendError, match="forbids"):
        reader._run_read_only("--offset")
