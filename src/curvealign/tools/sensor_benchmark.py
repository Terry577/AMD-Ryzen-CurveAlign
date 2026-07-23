"""Benchmark one explicitly selected Sensor Helper voltage sensor."""

import argparse
import csv
import json
from collections.abc import Sequence
from dataclasses import asdict
from pathlib import Path

from curvealign.diagnostics.models import SensorBenchmarkSample, SensorBenchmarkSummary
from curvealign.diagnostics.sensor_analysis import analyze_sensor_samples
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient


def write_sensor_benchmark(
    output_directory: Path,
    samples: Sequence[SensorBenchmarkSample],
    summary: SensorBenchmarkSummary,
) -> None:
    """Write benchmark sample CSV and summary JSON."""
    output_directory.mkdir(parents=True, exist_ok=True)
    with (output_directory / "sensor-benchmark.csv").open(
        "w", newline="", encoding="utf-8"
    ) as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=[
                "requested_at_ns",
                "received_at_ns",
                "helper_monotonic_ns",
                "wall_time_utc",
                "sequence",
                "update_sequence",
                "voltage_v",
                "changed",
            ],
        )
        writer.writeheader()
        for sample in samples:
            writer.writerow(asdict(sample))
    payload = asdict(summary)
    payload["polling_status"] = summary.polling_status.value
    payload["refresh_status"] = summary.refresh_status.value
    (output_directory / "sensor-benchmark-summary.json").write_text(
        json.dumps(payload, indent=2) + "\n",
        encoding="utf-8",
    )


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sensor-id", required=True)
    parser.add_argument(
        "--sensor-helper",
        type=Path,
        default=Path("sensor-helper/bin/Release/net8.0-windows/CurveAlign.SensorHelper.exe"),
    )
    parser.add_argument("--duration", type=float, default=30.0)
    parser.add_argument("--interval-ms", type=int, default=150)
    parser.add_argument("--output", type=Path, default=Path("reports/sensor-benchmark"))
    args = parser.parse_args()
    client = SensorHelperClient(args.sensor_helper)
    samples = client.stream(
        args.sensor_id,
        duration_seconds=args.duration,
        interval_ms=args.interval_ms,
    )
    summary = analyze_sensor_samples(samples, target_interval_ms=args.interval_ms)
    write_sensor_benchmark(args.output, samples, summary)
    print(f"Polling: {summary.polling_status.value}")
    print(f"Likely refresh: {summary.refresh_status.value}")
    print(f"Report: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
