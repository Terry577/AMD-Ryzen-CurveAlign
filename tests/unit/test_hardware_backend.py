import subprocess
from pathlib import Path
from unittest.mock import patch

import pytest

from curvealign.application.controller import restore_all_cores_to_zero
from curvealign.domain.errors import BackendError, OffsetOutOfRangeError
from curvealign.domain.models import CoreTopology
from curvealign.infrastructure.mock import MockCurveOptimizerBackend
from curvealign.infrastructure.smu.ryzen_smu_cli import RyzenSmuCliBackend


def executable(tmp_path: Path) -> Path:
    path = tmp_path / "ryzen-smu-cli.exe"
    path.write_bytes(b"placeholder")
    return path


def test_hardware_backend_write_is_complete_shell_free_and_verified(tmp_path) -> None:
    topology = CoreTopology({0: (0, 2), 1: (1, 3)})
    responses = [
        subprocess.CompletedProcess([], 0, "Applied\n", ""),
        subprocess.CompletedProcess([], 0, "Current PBO offsets:\n0,-7\n", ""),
    ]
    backend = RyzenSmuCliBackend(
        executable(tmp_path),
        topology,
        hardware_writes_enabled=True,
    )
    with patch("subprocess.run", side_effect=responses) as run:
        backend.set_offsets({0: 0, 1: -7})
        backend.verify_offsets({0: 0, 1: -7})
    write_arguments = run.call_args_list[0].args[0]
    assert write_arguments[1:] == ["--offset", "0:0,1:-7"]
    assert run.call_args_list[0].kwargs["shell"] is False
    assert run.call_args_list[0].kwargs["timeout"] == 10.0
    assert "creationflags" in run.call_args_list[0].kwargs


def test_hardware_backend_gate_bounds_and_complete_layout(tmp_path) -> None:
    topology = CoreTopology({0: (0,), 1: (1,)})
    disabled = RyzenSmuCliBackend(
        executable(tmp_path),
        topology,
        hardware_writes_enabled=False,
    )
    with pytest.raises(BackendError, match="disabled"):
        disabled.set_offsets({0: 0, 1: 0})
    enabled = RyzenSmuCliBackend(
        executable(tmp_path),
        topology,
        hardware_writes_enabled=True,
    )
    with pytest.raises(BackendError, match="complete"):
        enabled.set_offsets({0: 0})
    with pytest.raises(OffsetOutOfRangeError):
        enabled.set_offsets({0: 0, 1: -101})


def test_restore_retries_once_and_verifies_zero() -> None:
    class FailFirstWriteBackend(MockCurveOptimizerBackend):
        def __init__(self, topology: CoreTopology) -> None:
            super().__init__(topology)
            self.failed = False

        def set_all_offsets(self, offset: int) -> None:
            if not self.failed:
                self.failed = True
                raise BackendError("first write failed")
            super().set_all_offsets(offset)

    backend = FailFirstWriteBackend(CoreTopology({0: (0,), 1: (1,)}))
    backend.set_offsets({0: -10, 1: -20})
    result = restore_all_cores_to_zero(backend)
    assert result.success
    assert result.attempts == 2
    assert backend.get_offsets() == {0: 0, 1: 0}
