"""Run a read-only staggered light workload on all logical processors by default."""

import argparse
import csv
import json
from dataclasses import asdict
from pathlib import Path

from curvealign.diagnostics.models import (
    AllLogicalWorkloadProbeResult,
    LogicalProcessorLocation,
    WindowsTopologySnapshot,
    WorkloadProbeResult,
)
from curvealign.infrastructure.topology.windows_native import collect_windows_topology
from curvealign.infrastructure.workload.light_load import (
    run_all_logical_workload_probe,
    run_workload_probe,
)


def _write_result(
    output: Path,
    result: AllLogicalWorkloadProbeResult | WorkloadProbeResult,
) -> None:
    output.mkdir(parents=True, exist_ok=True)
    with (output / "workload-probe.csv").open("w", newline="", encoding="utf-8") as handle:
        if isinstance(result, AllLogicalWorkloadProbeResult):
            first_cycles = next(iter(result.cycles_by_logical_cpu.values()))
            fieldnames = ["logical_processor_id", *asdict(first_cycles[0]).keys()]
            writer = csv.DictWriter(handle, fieldnames=fieldnames)
            writer.writeheader()
            for logical_id, cycles in result.cycles_by_logical_cpu.items():
                for cycle in cycles:
                    writer.writerow({"logical_processor_id": logical_id, **asdict(cycle)})
        else:
            fieldnames = list(asdict(result.cycles[0]))
            writer = csv.DictWriter(handle, fieldnames=fieldnames)
            writer.writeheader()
            for cycle in result.cycles:
                writer.writerow(asdict(cycle))
    payload = asdict(result.summary)
    payload["status"] = result.summary.status.value
    (output / "workload-summary.json").write_text(
        json.dumps(payload, indent=2) + "\n",
        encoding="utf-8",
    )


def _all_logical_targets(
    topology: WindowsTopologySnapshot,
) -> tuple[LogicalProcessorLocation, ...]:
    return tuple(
        sorted(
            (logical for core in topology.physical_cores for logical in core.logical_processors),
            key=lambda logical: logical.global_id,
        )
    )


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--physical-core",
        type=int,
        help="Use legacy single-core mode; omit to load every logical processor.",
    )
    parser.add_argument("--logical-cpu", type=int)
    parser.add_argument("--load", type=float, default=5.0)
    parser.add_argument("--duration", type=float, default=60.0)
    parser.add_argument("--output", type=Path, default=Path("reports/workload-probe"))
    args = parser.parse_args()

    topology = collect_windows_topology()
    result: AllLogicalWorkloadProbeResult | WorkloadProbeResult
    if args.physical_core is None:
        if args.logical_cpu is not None:
            parser.error("--logical-cpu requires --physical-core")
        result = run_all_logical_workload_probe(
            _all_logical_targets(topology),
            load_percent=args.load,
            duration_seconds=args.duration,
        )
        mode = "all logical processors"
    else:
        try:
            core = topology.physical_cores[args.physical_core]
        except IndexError:
            parser.error(f"unknown physical core {args.physical_core}")
        if args.logical_cpu is None:
            target = core.logical_processors[0]
        else:
            matches = [
                logical
                for logical in core.logical_processors
                if logical.global_id == args.logical_cpu
            ]
            if not matches:
                parser.error("--logical-cpu must belong to --physical-core")
            target = matches[0]
        result = run_workload_probe(
            target,
            sibling_global_ids=tuple(item.global_id for item in core.logical_processors),
            load_percent=args.load,
            duration_seconds=args.duration,
        )
        mode = f"physical core {args.physical_core}"
    _write_result(args.output, result)
    print(f"Workload probe ({mode}): {result.summary.status.value}")
    print(f"Report: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
