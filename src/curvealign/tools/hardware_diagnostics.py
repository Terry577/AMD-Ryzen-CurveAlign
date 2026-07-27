"""Run unified read-only CurveAlign Phase 0 hardware diagnostics."""

from __future__ import annotations

import argparse
import csv
import json
import shutil
from dataclasses import asdict, is_dataclass
from datetime import datetime
from enum import Enum
from pathlib import Path
from typing import Any, cast

from curvealign.diagnostics.hwinfo import (
    compare_hwinfo,
    load_curvealign_sensor_csv,
    load_hwinfo_csv,
)
from curvealign.diagnostics.models import (
    AllLogicalWorkloadProbeResult,
    DiagnosticStatus,
    LogicalProcessorLocation,
    WindowsTopologySnapshot,
    WorkloadProbeResult,
)
from curvealign.diagnostics.reporting import (
    phase_conclusion,
    render_diagnostics_summary,
)
from curvealign.diagnostics.sensor_analysis import analyze_sensor_samples
from curvealign.diagnostics.system import collect_system_snapshot
from curvealign.domain.errors import CurveAlignError
from curvealign.domain.models import CoreTopology
from curvealign.infrastructure.sensors.helper_client import SensorHelperClient
from curvealign.infrastructure.topology.ranking import (
    ManualCoreRankingProvider,
    WindowsCppcRankingProvider,
    parse_manual_ranking,
)
from curvealign.infrastructure.topology.windows_native import collect_windows_topology
from curvealign.infrastructure.workload.light_load import (
    run_all_logical_workload_probe,
    run_workload_probe,
)
from curvealign.tools.sensor_benchmark import write_sensor_benchmark
from curvealign.tools.smu_probe import collect_probe


def _json_default(value: object) -> Any:
    if isinstance(value, Enum):
        return value.value
    if is_dataclass(value):
        return asdict(cast(Any, value))
    if isinstance(value, datetime):
        return value.isoformat()
    raise TypeError(f"cannot serialize {type(value).__name__}")


def _write_json(path: Path, payload: object) -> None:
    path.write_text(
        json.dumps(payload, indent=2, ensure_ascii=False, default=_json_default) + "\n",
        encoding="utf-8",
    )


def _topology_to_core_topology(snapshot: WindowsTopologySnapshot) -> CoreTopology:
    return CoreTopology(
        {
            core.physical_core_id: tuple(logical.global_id for logical in core.logical_processors)
            for core in snapshot.physical_cores
        }
    )


def _write_workload(
    output: Path,
    result: AllLogicalWorkloadProbeResult | WorkloadProbeResult,
) -> None:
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
    _write_json(output / "workload-summary.json", result.summary)


def _all_logical_targets(
    topology: WindowsTopologySnapshot,
) -> tuple[LogicalProcessorLocation, ...]:
    return tuple(
        sorted(
            (logical for core in topology.physical_cores for logical in core.logical_processors),
            key=lambda logical: logical.global_id,
        )
    )


def _write_not_tested_response(output: Path) -> None:
    (output / "sensor-response.csv").write_text(
        "monotonic_ns,stage,voltage_v,target_cpu_usage_percent,"
        "sensor_sequence,sensor_update_sequence\n",
        encoding="utf-8",
    )
    _write_json(
        output / "sensor-response-summary.json",
        {
            "status": DiagnosticStatus.NOT_TESTED.value,
            "reason": "Run curvealign.tools.sensor_response_probe separately.",
        },
    )


def _copy_sensor_response(output: Path, source: Path) -> dict[str, Any]:
    """Copy a previously completed read-only A-E response report."""
    required = ("sensor-response.csv", "sensor-response-summary.json")
    missing = [name for name in required if not (source / name).is_file()]
    if missing:
        raise ValueError("sensor response directory is missing: " + ", ".join(sorted(missing)))
    for name in required:
        shutil.copy2(source / name, output / name)
    try:
        payload = json.loads((source / "sensor-response-summary.json").read_text(encoding="utf-8"))
    except (json.JSONDecodeError, OSError) as exc:
        raise ValueError("sensor response summary is not valid JSON") from exc
    if not isinstance(payload, dict):
        raise ValueError("sensor response summary must be a JSON object")
    return payload


def _refresh_status_with_dynamic_response(
    benchmark_status: DiagnosticStatus,
    response_summary: dict[str, Any],
) -> DiagnosticStatus:
    """Use a completed dynamic response only to resolve an inconclusive idle probe."""
    if (
        benchmark_status is DiagnosticStatus.UNVERIFIED
        and response_summary.get("status") == DiagnosticStatus.PASS.value
    ):
        return DiagnosticStatus.PASS
    return benchmark_status


def main() -> int:
    """Command-line entry point."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--smu-exe",
        type=Path,
        default=Path("third_party/ryzen-smu-cli/ryzen-smu-cli.exe"),
    )
    parser.add_argument(
        "--sensor-helper",
        type=Path,
        default=Path("sensor-helper/bin/Release/net8.0-windows/CurveAlign.SensorHelper.exe"),
    )
    parser.add_argument("--sensor-id")
    parser.add_argument(
        "--physical-core",
        type=int,
        help="Use legacy single-core workload mode; omit for all logical processors.",
    )
    parser.add_argument("--duration", type=float, default=30.0)
    parser.add_argument("--interval-ms", type=int, default=150)
    parser.add_argument("--manual-ranking")
    parser.add_argument("--ranking-notes", default="")
    hwinfo_group = parser.add_mutually_exclusive_group()
    hwinfo_group.add_argument("--hwinfo-csv", type=Path)
    hwinfo_group.add_argument(
        "--hwinfo-manual-confirmed",
        action="store_true",
        help="Record an explicit qualitative user confirmation without CSV metrics.",
    )
    parser.add_argument("--hwinfo-manual-notes", default="")
    parser.add_argument(
        "--sensor-response-dir",
        type=Path,
        help="Reuse an existing read-only A-E sensor-response report directory.",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=Path("reports/hardware-diagnostics"),
    )
    args = parser.parse_args()
    timestamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    output = args.output / timestamp
    output.mkdir(parents=True, exist_ok=False)
    print("READ-ONLY DIAGNOSTICS: no Curve Optimizer write command is available.")

    checks = {
        name: DiagnosticStatus.NOT_TESTED
        for name in (
            "Windows support",
            "Administrator privilege",
            "AMD CPU",
            "CPU model",
            "Physical core count",
            "SMT mapping",
            "SMU/Windows cross-mapping",
            "SMU CLI read",
            "CO parsing",
            "Voltage sensor candidates",
            "150 ms polling",
            "Underlying refresh speed",
            "HWiNFO trend agreement",
            "5% core workload",
            "Affinity stability",
            "Core ranking",
        )
    }
    details: dict[str, str] = {}

    system = collect_system_snapshot()
    _write_json(output / "system.json", system)
    checks["Windows support"] = (
        DiagnosticStatus.PASS if system.windows_supported else DiagnosticStatus.FAIL
    )
    checks["Administrator privilege"] = (
        DiagnosticStatus.PASS if system.is_administrator else DiagnosticStatus.FAIL
    )
    checks["AMD CPU"] = DiagnosticStatus.PASS if system.is_amd else DiagnosticStatus.FAIL
    checks["CPU model"] = (
        DiagnosticStatus.PASS
        if "9800X3D" in system.cpu_model.upper()
        else DiagnosticStatus.UNVERIFIED
    )
    details["CPU model"] = system.cpu_model or "unavailable"

    topology = None
    try:
        topology = collect_windows_topology()
        unique_logical = {
            logical.global_id
            for core in topology.physical_cores
            for logical in core.logical_processors
        }
        checks["Physical core count"] = (
            DiagnosticStatus.PASS
            if len(topology.physical_cores) == 8
            else DiagnosticStatus.UNVERIFIED
        )
        mapping_valid = len(unique_logical) == topology.logical_processor_count and all(
            core.logical_processors for core in topology.physical_cores
        )
        checks["SMT mapping"] = DiagnosticStatus.PASS if mapping_valid else DiagnosticStatus.FAIL
        checks["SMU/Windows cross-mapping"] = DiagnosticStatus.UNVERIFIED
        details["SMT mapping"] = (
            f"{len(topology.physical_cores)} physical, "
            f"{topology.logical_processor_count} logical; Windows native mapping parsed"
        )
        details["SMU/Windows cross-mapping"] = (
            "Arca ryzen-smu-cli exposes physical slots but not a complete Windows SMT mapping; "
            "informational and non-blocking for this read-only Phase 0 scope"
        )
    except OSError as exc:
        details["SMT mapping"] = str(exc)
    topology_payload: dict[str, Any] = (
        asdict(topology)
        if topology is not None
        else {"status": "NOT TESTED", "reason": details.get("SMT mapping", "")}
    )

    smu_report = None
    try:
        smu_report = collect_probe(args.smu_exe)
        checks["SMU CLI read"] = DiagnosticStatus.PASS
        offset_count = len(smu_report["offsets"]["cli_logical_order"])
        enabled_count = sum(smu_report["enabled_cores"]["statuses"].values())
        checks["CO parsing"] = (
            DiagnosticStatus.PASS if offset_count == enabled_count else DiagnosticStatus.FAIL
        )
        details["CO parsing"] = f"{offset_count} offsets, {enabled_count} enabled CLI cores"
    except (CurveAlignError, OSError, ValueError) as exc:
        smu_report = {"status": "FAIL", "error": str(exc), "write_attempted": False}
        checks["SMU CLI read"] = DiagnosticStatus.FAIL
        checks["CO parsing"] = DiagnosticStatus.FAIL
    _write_json(output / "smu-readonly.json", smu_report)

    mapping_comparison: list[dict[str, object]] = []
    if topology is not None:
        for core in topology.physical_cores:
            mapping_comparison.append(
                {
                    "windows_physical_core": core.physical_core_id,
                    "windows_logical_cpus": [
                        logical.global_id for logical in core.logical_processors
                    ],
                    "ryzen_smu_cli_logical_index": None,
                    "ryzen_smu_cli_physical_mapping": None,
                    "mapping_confidence": "UNVERIFIED_NON_BLOCKING",
                }
            )
    topology_payload["smu_mapping_comparison"] = mapping_comparison
    _write_json(output / "cpu-topology.json", topology_payload)

    sensors: list[dict[str, Any]] = []
    helper = None
    try:
        helper = SensorHelperClient(args.sensor_helper)
        sensors = helper.enumerate_sensors()
        candidates = [sensor for sensor in sensors if sensor.get("voltage_candidate")]
        checks["Voltage sensor candidates"] = (
            DiagnosticStatus.PASS if candidates else DiagnosticStatus.UNVERIFIED
        )
        details["Voltage sensor candidates"] = f"{len(candidates)} marked candidates"
    except (CurveAlignError, OSError, ValueError) as exc:
        checks["Voltage sensor candidates"] = DiagnosticStatus.FAIL
        details["Voltage sensor candidates"] = str(exc)
    _write_json(output / "sensors.json", sensors)

    benchmark_samples = []
    if args.sensor_id and helper is not None:
        try:
            benchmark_samples = helper.stream(
                args.sensor_id,
                duration_seconds=args.duration,
                interval_ms=args.interval_ms,
            )
            benchmark = analyze_sensor_samples(
                benchmark_samples,
                target_interval_ms=args.interval_ms,
            )
            write_sensor_benchmark(output, benchmark_samples, benchmark)
            checks["150 ms polling"] = benchmark.polling_status
            checks["Underlying refresh speed"] = benchmark.refresh_status
            details["Underlying refresh speed"] = (
                f"idle value-change estimate {benchmark.likely_refresh_interval_ms} ms; "
                "heuristic only"
            )
        except (CurveAlignError, OSError, ValueError) as exc:
            checks["150 ms polling"] = DiagnosticStatus.FAIL
            checks["Underlying refresh speed"] = DiagnosticStatus.FAIL
            details["Underlying refresh speed"] = str(exc)
    if not benchmark_samples:
        (output / "sensor-benchmark.csv").write_text(
            "requested_at_ns,received_at_ns,helper_monotonic_ns,wall_time_utc,"
            "sequence,update_sequence,voltage_v,changed\n",
            encoding="utf-8",
        )
        _write_json(
            output / "sensor-benchmark-summary.json",
            {
                "status": ("FAIL" if args.sensor_id and helper is not None else "NOT TESTED"),
                "reason": details.get(
                    "Underlying refresh speed",
                    "--sensor-id was not supplied",
                ),
            },
        )

    if args.hwinfo_csv and benchmark_samples:
        hwinfo_summary = compare_hwinfo(
            load_curvealign_sensor_csv(output / "sensor-benchmark.csv"),
            load_hwinfo_csv(args.hwinfo_csv),
        )
        _write_json(output / "hwinfo-comparison.json", hwinfo_summary)
        checks["HWiNFO trend agreement"] = (
            DiagnosticStatus.FAIL
            if hwinfo_summary.possibly_different_sensor_type
            else DiagnosticStatus.PASS
        )
    elif args.hwinfo_manual_confirmed:
        checks["HWiNFO trend agreement"] = DiagnosticStatus.PASS
        details["HWiNFO trend agreement"] = (
            "User manually confirmed similar voltage level and trend; "
            "qualitative only, no CSV error metrics"
        )
        _write_json(
            output / "hwinfo-comparison.json",
            {
                "status": DiagnosticStatus.PASS.value,
                "method": "manual_qualitative_confirmation",
                "notes": args.hwinfo_manual_notes,
                "quantitative_metrics": DiagnosticStatus.NOT_TESTED.value,
            },
        )
    if args.sensor_response_dir is None:
        _write_not_tested_response(output)
    else:
        response_summary = _copy_sensor_response(output, args.sensor_response_dir)
        resolved_refresh = _refresh_status_with_dynamic_response(
            checks["Underlying refresh speed"],
            response_summary,
        )
        if resolved_refresh is not checks["Underlying refresh speed"]:
            checks["Underlying refresh speed"] = resolved_refresh
            idle_estimate = details.get("Underlying refresh speed", "unavailable")
            details["Underlying refresh speed"] = (
                f"{idle_estimate}; accepted with completed A-E dynamic response PASS"
            )

    if topology is not None:
        try:
            workload: AllLogicalWorkloadProbeResult | WorkloadProbeResult
            if args.physical_core is None:
                workload = run_all_logical_workload_probe(
                    _all_logical_targets(topology),
                    load_percent=5.0,
                    duration_seconds=args.duration,
                )
                details["5% core workload"] = (
                    f"{workload.summary.logical_processor_count} logical processors, "
                    f"{workload.summary.mean_busy_ratio_percent:.3f}% mean busy ratio"
                )
            else:
                core = topology.physical_cores[args.physical_core]
                target = core.logical_processors[0]
                workload = run_workload_probe(
                    target,
                    sibling_global_ids=tuple(item.global_id for item in core.logical_processors),
                    load_percent=5.0,
                    duration_seconds=args.duration,
                )
                details["5% core workload"] = f"legacy physical core {args.physical_core} mode"
            _write_workload(output, workload)
            checks["5% core workload"] = workload.summary.status
            checks["Affinity stability"] = (
                DiagnosticStatus.PASS if workload.summary.affinity_held else DiagnosticStatus.FAIL
            )
        except (OSError, RuntimeError, ValueError, IndexError) as exc:
            details["5% core workload"] = str(exc)
    if not (output / "workload-probe.csv").exists():
        (output / "workload-probe.csv").write_text(
            "sequence,started_ns,ended_ns,busy_ns,sleep_ns,observed_group,"
            "observed_processor_number,affinity_held\n",
            encoding="utf-8",
        )
        _write_json(
            output / "workload-summary.json",
            {"status": "NOT TESTED", "reason": details.get("5% core workload", "")},
        )

    ranking_payload: dict[str, object] = {"status": "NOT TESTED"}
    if topology is not None:
        cppc = WindowsCppcRankingProvider(topology).investigate()
        ranking_payload["windows_cppc"] = asdict(cppc)
        if args.manual_ranking:
            core_topology = _topology_to_core_topology(topology)
            ranking = parse_manual_ranking(
                args.manual_ranking,
                core_topology.physical_core_ids,
            )
            manual = ManualCoreRankingProvider(
                core_topology,
                ranking,
                cpu_model=system.cpu_model,
                notes=args.ranking_notes,
            )
            manual.save(output / "core-ranking.json")
            manual.save(Path("data/core-ranking.json"))
            checks["Core ranking"] = DiagnosticStatus.PASS
        else:
            ranking_payload["status"] = cppc.provider_status
            checks["Core ranking"] = (
                DiagnosticStatus.PASS
                if cppc.provider_status == "FULL"
                else DiagnosticStatus.UNVERIFIED
            )
    if not (output / "core-ranking.json").exists():
        _write_json(output / "core-ranking.json", ranking_payload)

    summary = render_diagnostics_summary(checks, details)
    (output / "diagnostics-summary.md").write_text(summary, encoding="utf-8")
    conclusion = phase_conclusion(checks)
    print(f"Conclusion: {conclusion.value}")
    print(f"Report: {output.resolve()}")
    return 0 if conclusion.value != "PHASE_0_FAIL" else 2


if __name__ == "__main__":
    raise SystemExit(main())
