import pytest

from curvealign.domain.errors import BackendError
from curvealign.infrastructure.smu.parser import parse_core_statuses, parse_offsets_terse


def test_parse_offsets_terse() -> None:
    assert parse_offsets_terse("Current PBO offsets:\n0,-7,-21,-50\n") == [0, -7, -21, -50]


@pytest.mark.parametrize(
    "stdout",
    [
        "",
        "0,-7\n",
        "Current PBO offsets:\n",
        "Current PBO offsets:\n0,-101\n",
        "Current PBO offsets:\n0,,7\n",
    ],
)
def test_malformed_offset_output_is_rejected(stdout: str) -> None:
    with pytest.raises(BackendError):
        parse_offsets_terse(stdout)


def test_parse_physical_or_enabled_core_status() -> None:
    stdout = "Fused status of physical cores:\nCore 0: Enabled\nCore 1: Disabled\n"
    assert parse_core_statuses(stdout) == {0: True, 1: False}


def test_core_status_must_be_contiguous_and_unique() -> None:
    with pytest.raises(BackendError):
        parse_core_statuses("Core 0: Enabled\nCore 2: Enabled")
    with pytest.raises(BackendError):
        parse_core_statuses("Core 0: Enabled\nCore 0: Disabled")
