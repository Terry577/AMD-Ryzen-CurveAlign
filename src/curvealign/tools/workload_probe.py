"""Run a read-only closed-loop workload pinned to one verified physical core."""

import argparse
import csv
import json
from dataclasses import asdict
from pathlib import Path

from curvealign.infrastructure.topology.windows_native import collect_windows_topology
from curvealign.infrastructure.workload.light_load import run_workload_probe


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--physical-core", type=int, required=True)
    parser.add_argument("--logical-cpu", type=int)
    parser.add_argument("--load", type=float, default=5.0)
    parser.add_argument("--duration", type=float, default=60.0)
    parser.add_argument("--output", type=Path, default=Path("reports/workload-probe"))
    args = parser.parse_args()

    topology = collect_windows_topology()
    try:
        core = topology.physical_cores[args.physical_core]
    except IndexError:
        parser.error(f"unknown physical core {args.physical_core}")
    if args.logical_cpu is None:
        target = core.logical_processors[0]
    else:
        matches = [
            logical for logical in core.logical_processors if logical.global_id == args.logical_cpu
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
    args.output.mkdir(parents=True, exist_ok=True)
    with (args.output / "workload-probe.csv").open("w", newline="", encoding="utf-8") as handle:
        fieldnames = list(asdict(result.cycles[0]))
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for cycle in result.cycles:
            writer.writerow(asdict(cycle))
    payload = asdict(result.summary)
    payload["status"] = result.summary.status.value
    (args.output / "workload-summary.json").write_text(
        json.dumps(payload, indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"Workload probe: {result.summary.status.value}")
    print(f"Report: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
