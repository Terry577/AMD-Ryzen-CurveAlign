import pytest

from curvealign.algorithm.limits import candidate_offsets, validate_co_offset, validate_offsets
from curvealign.domain.errors import OffsetOutOfRangeError


@pytest.mark.parametrize("offset", [0, -1, -30, -50])
def test_valid_offsets_are_preserved(offset: int) -> None:
    assert validate_co_offset(offset) == offset


@pytest.mark.parametrize("offset", [1, -51, -70, -100, True, 1.5, "-7"])
def test_invalid_offsets_are_rejected_not_clamped(offset: object) -> None:
    with pytest.raises(OffsetOutOfRangeError):
        validate_co_offset(offset)  # type: ignore[arg-type]


def test_candidate_sequence_is_linear_and_inclusive() -> None:
    values = list(candidate_offsets())
    assert values == list(range(0, -31, -1))
    assert len(values) == 31
    assert list(candidate_offsets(-7)) == [0, -1, -2, -3, -4, -5, -6, -7]
    assert list(candidate_offsets(-7, start_offset=-3)) == [-3, -4, -5, -6, -7]
    with pytest.raises(OffsetOutOfRangeError, match="negative"):
        list(candidate_offsets(0))
    with pytest.raises(OffsetOutOfRangeError, match="below minimum"):
        list(candidate_offsets(-7, start_offset=-8))


def test_offset_mapping_requires_valid_core_ids() -> None:
    assert validate_offsets({0: 0, 7: -50}) == {0: 0, 7: -50}
    with pytest.raises(OffsetOutOfRangeError):
        validate_offsets({})
    with pytest.raises(OffsetOutOfRangeError):
        validate_offsets({-1: -5})
