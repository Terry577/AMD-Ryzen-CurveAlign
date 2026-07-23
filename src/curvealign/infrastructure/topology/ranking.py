"""Manual and best-effort Windows CPPC core-ranking providers."""

import json
from dataclasses import dataclass
from datetime import UTC, datetime
from pathlib import Path

from curvealign.diagnostics.models import WindowsTopologySnapshot
from curvealign.domain.models import CoreTopology, RankedCore


def parse_manual_ranking(value: str, physical_core_ids: tuple[int, ...]) -> list[int]:
    """Parse a complete comma-separated physical-core order."""
    try:
        ranking = [int(item.strip()) for item in value.split(",") if item.strip()]
    except ValueError as exc:
        raise ValueError("manual ranking must contain comma-separated integers") from exc
    expected = set(physical_core_ids)
    if len(ranking) != len(expected) or set(ranking) != expected:
        raise ValueError("manual ranking must contain every physical core exactly once")
    return ranking


class ManualCoreRankingProvider:
    """Persist and provide a user-verified complete physical-core ranking."""

    def __init__(
        self,
        topology: CoreTopology,
        ranking: list[int],
        *,
        cpu_model: str,
        notes: str = "",
    ) -> None:
        if ranking != parse_manual_ranking(
            ",".join(str(item) for item in ranking),
            topology.physical_core_ids,
        ):
            raise ValueError("invalid manual ranking")
        self._topology = topology
        self._ranking = ranking
        self._cpu_model = cpu_model
        self._notes = notes
        self._created_at = datetime.now(UTC)

    def get_ranked_physical_cores(self) -> list[RankedCore]:
        """Return the complete manual ranking."""
        return [
            RankedCore(
                physical_core_id=core_id,
                logical_cpu_ids=self._topology.logical_ids_for(core_id),
                rank=index,
                quality_score=None,
                is_gold_core=index == 1,
                is_silver_core=index == 2,
                source="manual",
            )
            for index, core_id in enumerate(self._ranking, start=1)
        ]

    def save(self, path: Path) -> None:
        """Save ranking provenance and notes."""
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(
            json.dumps(
                {
                    "schema_version": 1,
                    "cpu_model": self._cpu_model,
                    "physical_core_count": len(self._ranking),
                    "ranking": self._ranking,
                    "created_at_utc": self._created_at.isoformat(),
                    "source": "manual",
                    "notes": self._notes,
                },
                indent=2,
            )
            + "\n",
            encoding="utf-8",
            newline="\n",
        )


@dataclass(frozen=True)
class CppcRankingInvestigation:
    """Best-effort ordering evidence without invented tie breakers."""

    provider_status: str
    ordered_groups: tuple[tuple[int, ...], ...]
    evidence: tuple[str, ...]


class WindowsCppcRankingProvider:
    """Investigate public Windows efficiency/preference evidence."""

    def __init__(self, topology: WindowsTopologySnapshot) -> None:
        self._topology = topology

    def investigate(self) -> CppcRankingInvestigation:
        """Return FULL only if public evidence uniquely orders every core."""
        by_capability: dict[tuple[int, int], list[int]] = {}
        for core in self._topology.physical_cores:
            if core.efficiency_class is not None or core.scheduling_class is not None:
                key = (
                    core.efficiency_class if core.efficiency_class is not None else -1,
                    core.scheduling_class if core.scheduling_class is not None else -1,
                )
                by_capability.setdefault(key, []).append(core.physical_core_id)
        groups = tuple(tuple(by_capability[value]) for value in sorted(by_capability, reverse=True))
        if not groups:
            status = "UNAVAILABLE"
        elif len(groups) == len(self._topology.physical_cores) and all(
            len(group) == 1 for group in groups
        ):
            status = "FULL"
        else:
            status = "PARTIAL"
        evidence = (
            *(
                f"EfficiencyClass {value[0]}, SchedulingClass {value[1]}: "
                f"cores {by_capability[value]}"
                for value in sorted(by_capability, reverse=True)
            ),
            (
                "Windows public CPU Set data does not expose a complete AMD CPPC "
                "preferred-core ranking."
            ),
        )
        return CppcRankingInvestigation(status, groups, evidence)

    def get_ranked_physical_cores(self) -> list[RankedCore]:
        """Return a ranking only when Windows evidence is complete and unique."""
        investigation = self.investigate()
        if investigation.provider_status != "FULL":
            raise ValueError(
                f"Windows CPPC ranking is {investigation.provider_status}; "
                "manual ranking is required"
            )
        return [
            RankedCore(
                physical_core_id=group[0],
                logical_cpu_ids=tuple(
                    logical.global_id
                    for logical in self._topology.physical_cores[group[0]].logical_processors
                ),
                rank=index,
                quality_score=None,
                is_gold_core=index == 1,
                is_silver_core=index == 2,
                source="windows-cppc",
            )
            for index, group in enumerate(investigation.ordered_groups, start=1)
        ]
