"""Run the required deterministic eight-core alignment simulation."""

import argparse
from pathlib import Path

from curvealign.algorithm.aligner import AlignmentEngine
from curvealign.domain.models import CoreTopology, CpuInfo
from curvealign.infrastructure.mock import (
    MockCoreRankingProvider,
    MockCurveOptimizerBackend,
    MockVoltageProvider,
    MockWorkloadController,
)
from curvealign.infrastructure.persistence.result_store import write_report_bundle

EXPECTED_OFFSETS = {
    3: 0,
    1: -7,
    6: -17,
    0: -21,
    5: -25,
    2: -29,
    7: -31,
    4: -34,
}
RANKING = [3, 1, 6, 0, 5, 2, 7, 4]


def run_mock(output_directory: Path) -> dict[int, int]:
    """Run the eight-core scenario, export reports, and return calculated offsets."""
    topology = CoreTopology(
        physical_to_logical={core_id: (core_id, core_id + 8) for core_id in range(8)}
    )
    backend = MockCurveOptimizerBackend(topology)
    workload = MockWorkloadController(topology)
    voltage = MockVoltageProvider(backend, workload, EXPECTED_OFFSETS)
    ranking = MockCoreRankingProvider(topology, RANKING)
    engine = AlignmentEngine(
        backend=backend,
        voltage_provider=voltage,
        workload=workload,
        ranking_provider=ranking,
        cpu_info=CpuInfo(
            manufacturer="AuthenticAMD",
            model="Mock AMD Ryzen 7 9800X3D",
            physical_core_count=8,
            logical_processor_count=16,
            smt_enabled=True,
        ),
        settle=lambda _seconds: None,
    )
    session = engine.run("mock/core-voltage")
    write_report_bundle(session, output_directory)
    if any(offset != 0 for offset in backend.get_offsets().values()):
        raise RuntimeError("mock session did not restore all cores to zero")
    return {result.physical_core_id: result.calculated_offset for result in session.results}


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=Path("reports/mock"))
    args = parser.parse_args()
    offsets = run_mock(args.output)
    for core_id in RANKING:
        print(f"Core {core_id}: {offsets[core_id]:3d}")
    print(f"Reports: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
