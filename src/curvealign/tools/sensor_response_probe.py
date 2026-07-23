"""Observe voltage across idle and staggered all-logical-processor load stages."""

import argparse
import csv
import json
import time
from concurrent.futures import ThreadPoolExecutor
from dataclasses import asdict
from pathlib import Path

import psutil

from curvealign.diagnostics.models import (
    AllLogicalWorkloadProbeResult,
    CpuUsageSnapshot,
    LogicalProcessorLocation,
    ResponseStageName,
    SensorResponseSample,
    WindowsTopologySnapshot,
)
from curvealign.diagnostics.response import (
    analyze_sensor_response,
    default_response_stages,
)
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient
from curvealign.infrastructure.topology.windows_native import collect_windows_topology
from curvealign.infrastructure.workload.light_load import (
    run_all_logical_workload_probe,
    run_workload_probe,
)


def _sample_idle(duration_seconds: float) -> list[CpuUsageSnapshot]:
    deadline = time.monotonic() + duration_seconds
    samples: list[CpuUsageSnapshot] = []
    psutil.cpu_percent(percpu=True)
    while time.monotonic() < deadline:
        samples.append(
            CpuUsageSnapshot(
                monotonic_ns=time.perf_counter_ns(),
                usage_percent=tuple(
                    float(value) for value in psutil.cpu_percent(interval=0.25, percpu=True)
                ),
            )
        )
    return samples


def _all_logical_targets(
    topology: WindowsTopologySnapshot,
) -> tuple[LogicalProcessorLocation, ...]:
    return tuple(
        sorted(
            (logical for core in topology.physical_cores for logical in core.logical_processors),
            key=lambda logical: logical.global_id,
        )
    )


def _all_workload_window(result: AllLogicalWorkloadProbeResult) -> tuple[int, int]:
    cycles = [
        cycle for worker_cycles in result.cycles_by_logical_cpu.values() for cycle in worker_cycles
    ]
    return min(cycle.started_ns for cycle in cycles), max(cycle.ended_ns for cycle in cycles)


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sensor-id", required=True)
    parser.add_argument(
        "--physical-core",
        type=int,
        help="Use legacy single-core mode; omit for all logical processors.",
    )
    parser.add_argument(
        "--sensor-helper",
        type=Path,
        default=Path("sensor-helper/bin/Release/net8.0-windows/CurveAlign.SensorHelper.exe"),
    )
    parser.add_argument("--interval-ms", type=int, default=150)
    parser.add_argument("--output", type=Path, default=Path("reports/sensor-response"))
    args = parser.parse_args()
    topology = collect_windows_topology()
    if args.physical_core is None:
        all_targets = _all_logical_targets(topology)
        target = None
        siblings: tuple[int, ...] = ()
        workload_scope = "all_logical_processors"
    else:
        try:
            core = topology.physical_cores[args.physical_core]
        except IndexError:
            parser.error(f"unknown physical core {args.physical_core}")
        target = core.logical_processors[0]
        siblings = tuple(item.global_id for item in core.logical_processors)
        all_targets = ()
        workload_scope = f"physical_core_{args.physical_core}"
    stages = default_response_stages()
    total_duration = sum(stage.duration_seconds for stage in stages)
    startup_allowance = 8.0 if all_targets else 2.0
    client = SensorHelperClient(args.sensor_helper)
    cpu_samples: list[CpuUsageSnapshot] = []

    with ThreadPoolExecutor(max_workers=1) as executor:
        future = executor.submit(
            client.stream,
            args.sensor_id,
            duration_seconds=total_duration + startup_allowance,
            interval_ms=args.interval_ms,
        )
        time.sleep(0.5)
        schedule_started_ns = time.perf_counter_ns()
        stage_windows: list[tuple[int, int, ResponseStageName]] = []
        for stage in stages:
            stage_started = time.perf_counter_ns()
            if stage.load_percent == 0:
                cpu_samples.extend(_sample_idle(stage.duration_seconds))
                stage_ended = time.perf_counter_ns()
            elif all_targets:
                all_workload = run_all_logical_workload_probe(
                    all_targets,
                    load_percent=stage.load_percent,
                    duration_seconds=stage.duration_seconds,
                )
                cpu_samples.extend(all_workload.cpu_usage)
                stage_started, stage_ended = _all_workload_window(all_workload)
            else:
                assert target is not None
                single_workload = run_workload_probe(
                    target,
                    sibling_global_ids=siblings,
                    load_percent=stage.load_percent,
                    duration_seconds=stage.duration_seconds,
                )
                cpu_samples.extend(single_workload.cpu_usage)
                stage_started = single_workload.cycles[0].started_ns
                stage_ended = single_workload.cycles[-1].ended_ns
            stage_windows.append((stage_started, stage_ended, stage.name))
        sensor_samples = future.result()

    response_samples: list[SensorResponseSample] = []
    for sensor_sample in sensor_samples:
        stage_name = next(
            (
                stage
                for started, ended, stage in stage_windows
                if started <= sensor_sample.received_at_ns <= ended
            ),
            None,
        )
        if stage_name is None or sensor_sample.received_at_ns < schedule_started_ns:
            continue
        nearest_cpu = (
            min(
                cpu_samples,
                key=lambda item: abs(item.monotonic_ns - sensor_sample.received_at_ns),
            )
            if cpu_samples
            else None
        )
        if nearest_cpu is None:
            target_usage = None
        elif target is None:
            target_usage = (
                sum(nearest_cpu.usage_percent) / len(nearest_cpu.usage_percent)
                if nearest_cpu.usage_percent
                else None
            )
        else:
            target_usage = (
                nearest_cpu.usage_percent[target.global_id]
                if target.global_id < len(nearest_cpu.usage_percent)
                else None
            )
        response_samples.append(
            SensorResponseSample(
                monotonic_ns=sensor_sample.received_at_ns,
                stage=stage_name,
                voltage_v=sensor_sample.voltage_v,
                target_cpu_usage_percent=target_usage,
                sensor_sequence=sensor_sample.sequence,
                sensor_update_sequence=sensor_sample.update_sequence,
            )
        )
    summary = analyze_sensor_response(response_samples)
    args.output.mkdir(parents=True, exist_ok=True)
    with (args.output / "sensor-response.csv").open("w", newline="", encoding="utf-8") as handle:
        fieldnames = list(asdict(response_samples[0]))
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for sample in response_samples:
            row = asdict(sample)
            row["stage"] = sample.stage.value
            writer.writerow(row)
    payload = asdict(summary)
    payload["status"] = summary.status.value
    payload["workload_scope"] = workload_scope
    (args.output / "sensor-response-summary.json").write_text(
        json.dumps(payload, indent=2) + "\n",
        encoding="utf-8",
    )
    print(f"Sensor response: {summary.status.value}")
    print(f"Report: {args.output.resolve()}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
