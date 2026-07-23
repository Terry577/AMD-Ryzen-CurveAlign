import pytest

from curvealign.infrastructure.topology.windows_topology import build_core_topology


def test_smt_mapping_keeps_threads_on_one_physical_core() -> None:
    topology = build_core_topology({0: [0, 8], 1: [1, 9], 2: [2, 10]})
    assert topology.logical_ids_for(1) == (1, 9)
    assert topology.physical_core_ids == (0, 1, 2)


def test_logical_cpu_cannot_appear_in_two_physical_cores() -> None:
    with pytest.raises(ValueError):
        build_core_topology({0: [0, 8], 1: [1, 8]})
