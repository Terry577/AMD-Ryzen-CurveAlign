"""Compare Sensor Benchmark CSV with manually recorded HWiNFO values."""

import argparse
import json
from dataclasses import asdict
from pathlib import Path

from curvealign.diagnostics.hwinfo import (
    compare_hwinfo,
    load_curvealign_sensor_csv,
    load_hwinfo_csv,
)


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--curvealign-csv", type=Path, required=True)
    parser.add_argument("--hwinfo-csv", type=Path, required=True)
    parser.add_argument(
        "--output",
        type=Path,
        default=Path("reports/hwinfo-comparison.json"),
    )
    args = parser.parse_args()
    summary = compare_hwinfo(
        load_curvealign_sensor_csv(args.curvealign_csv),
        load_hwinfo_csv(args.hwinfo_csv),
    )
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(
        json.dumps(asdict(summary), indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"Matched points: {summary.matched_points}")
    print(f"Possible different sensor type: {summary.possibly_different_sensor_type}")
    print(f"Report: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
