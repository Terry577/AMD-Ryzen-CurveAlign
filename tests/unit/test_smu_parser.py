import pytest

from curvealign.domain.errors import BackendError
from curvealign.infrastructure.smu.parser import (
    parse_core_statuses,
    parse_fmax,
    parse_legacy_core_statuses,
    parse_legacy_offsets_terse,
    parse_offsets_terse,
)


def test_parse_offsets_terse() -> None:
    assert parse_offsets_terse("0,-7,-21,-50\n") == [0, -7, -21, -50]


def test_parse_legacy_offsets_terse_without_weakening_arca_parser() -> None:
    stdout = "Current PBO offsets:\n0,-7,-21,-50\n"
    assert parse_legacy_offsets_terse(stdout) == [0, -7, -21, -50]
    with pytest.raises(BackendError):
        parse_offsets_terse(stdout)
    with pytest.raises(BackendError):
        parse_legacy_offsets_terse("0,-7,-21,-50\n")


def test_parse_fmax() -> None:
    assert parse_fmax("Current FMax: 5225 MHz.\n") == 5225


@pytest.mark.parametrize(
    "stdout",
    [
        "",
        "5225\n",
        "Current FMax: 5226 MHz.\n",
        "Current FMax: 5225 MHz.\nnoise\n",
    ],
)
def test_malformed_fmax_is_rejected(stdout: str) -> None:
    with pytest.raises(BackendError):
        parse_fmax(stdout)


@pytest.mark.parametrize(
    "stdout",
    [
        "",
        "Current PBO offsets:\n",
        "Current PBO offsets:\n0,-7\n",
        "0,-51\n",
        "0,,7\n",
    ],
)
def test_malformed_offset_output_is_rejected(stdout: str) -> None:
    with pytest.raises(BackendError):
        parse_offsets_terse(stdout)


def test_parse_physical_or_enabled_core_status() -> None:
    stdout = (
        "Factory-fused status of physical core slots:\n"
        "Physical core 0: Enabled\n"
        "Physical core 1: Disabled\n"
    )
    assert parse_core_statuses(stdout) == {0: True, 1: False}

    mapped = (
        "Physical core 0: Enabled (enabled core 0)\n"
        "Physical core 1: Disabled\n"
        "Physical core 2: Enabled (enabled core 1)\n"
    )
    assert parse_core_statuses(mapped) == {0: True, 1: False, 2: True}


def test_parse_legacy_core_statuses_without_accepting_it_as_arca() -> None:
    stdout = "Core 0: Enabled\nCore 1: Disabled\n"
    assert parse_legacy_core_statuses(stdout) == {0: True, 1: False}
    with pytest.raises(BackendError):
        parse_core_statuses(stdout)


def test_core_status_must_be_contiguous_and_unique() -> None:
    with pytest.raises(BackendError):
        parse_core_statuses("Physical core 0: Enabled\nPhysical core 2: Enabled")
    with pytest.raises(BackendError):
        parse_core_statuses("Physical core 0: Enabled\nPhysical core 0: Disabled")
    with pytest.raises(BackendError, match="mapping is incomplete"):
        parse_core_statuses("Physical core 0: Enabled (enabled core 0)\nPhysical core 1: Enabled")
    with pytest.raises(BackendError, match="not contiguous"):
        parse_core_statuses("Physical core 0: Enabled (enabled core 1)\nPhysical core 1: Disabled")
