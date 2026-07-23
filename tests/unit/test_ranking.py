import json

import pytest

from curvealign.diagnostics.models import (
    LogicalProcessorLocation,
    PhysicalCoreInfo,
    WindowsTopologySnapshot,
)
from curvealign.domain.models import CoreTopology
from curvealign.infrastructure.topology.ranking import (
    ManualCoreRankingProvider,
    WindowsCppcRankingProvider,
    parse_manual_ranking,
)


def native_topology(efficiency: list[int | None]) -> WindowsTopologySnapshot:
    cores = tuple(
        PhysicalCoreInfo(
            physical_core_id=index,
            logical_processors=(LogicalProcessorLocation(index, 0, index),),
            efficiency_class=value,
            scheduling_class=None,
            smt_flag=False,
        )
        for index, value in enumerate(efficiency)
    )
    return WindowsTopologySnapshot(
        processor_group_count=1,
        active_processors_per_group=(len(cores),),
        numa_nodes=(0,),
        physical_cores=cores,
        current_thread_group=0,
        current_thread_affinity_mask=3,
        process_available_global_ids=tuple(range(len(cores))),
        cppc_status="PARTIAL",
        cppc_evidence=(),
    )


def test_manual_ranking_is_complete_and_persisted(tmp_path) -> None:
    topology = CoreTopology({0: (0, 4), 1: (1, 5), 2: (2, 6), 3: (3, 7)})
    order = parse_manual_ranking("3,1,0,2", topology.physical_core_ids)
    provider = ManualCoreRankingProvider(
        topology,
        order,
        cpu_model="AMD Ryzen",
        notes="Ryzen Master observation",
    )
    ranked = provider.get_ranked_physical_cores()
    assert ranked[0].physical_core_id == 3
    assert ranked[0].is_gold_core
    assert ranked[1].is_silver_core
    path = tmp_path / "core-ranking.json"
    provider.save(path)
    payload = json.loads(path.read_text(encoding="utf-8"))
    assert payload["source"] == "manual"
    assert payload["ranking"] == order
    with pytest.raises(ValueError):
        parse_manual_ranking("3,1,1,2", topology.physical_core_ids)
    with pytest.raises(ValueError):
        parse_manual_ranking("x,1,0,2", topology.physical_core_ids)


def test_cppc_partial_does_not_invent_tie_order() -> None:
    provider = WindowsCppcRankingProvider(native_topology([10, 5, 5, 0]))
    investigation = provider.investigate()
    assert investigation.provider_status == "PARTIAL"
    assert investigation.ordered_groups[1] == (1, 2)
    with pytest.raises(ValueError, match="manual ranking"):
        provider.get_ranked_physical_cores()


def test_cppc_full_and_unavailable() -> None:
    full = WindowsCppcRankingProvider(native_topology([10, 5, 1]))
    assert full.investigate().provider_status == "FULL"
    assert [item.physical_core_id for item in full.get_ranked_physical_cores()] == [0, 1, 2]
    unavailable = WindowsCppcRankingProvider(native_topology([None, None]))
    assert unavailable.investigate().provider_status == "UNAVAILABLE"
