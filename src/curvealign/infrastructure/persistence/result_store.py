"""JSON and CSV report export."""

import csv
import json
import math
from pathlib import Path
from typing import Any

from curvealign import __version__
from curvealign.config.defaults import (
    BOOST_OVERRIDE_MHZ,
    DEFAULT_LOAD_PERCENT,
    DEFAULT_SEARCH_MINIMUM_OFFSET,
    DEFAULT_VOLTAGE_TOLERANCE_V,
    MAX_CO_OFFSET,
    SAMPLE_INTERVAL_SECONDS,
)
from curvealign.domain.models import AlignmentSessionResult, CoreAlignmentResult


def _core_type(result: CoreAlignmentResult) -> str:
    if result.is_gold_core:
        return "gold"
    if result.is_silver_core:
        return "silver"
    return "normal"


def session_to_dict(
    session: AlignmentSessionResult,
    *,
    configuration: dict[str, Any] | None = None,
) -> dict[str, Any]:
    """Convert a session into the versioned public JSON schema."""
    results: list[dict[str, Any]] = []
    for result in session.results:
        measurements: list[dict[str, Any]] = []
        for measurement in result.measurements:
            statistics = measurement.statistics
            measurements.append(
                {
                    "physical_core_id": measurement.physical_core_id,
                    "candidate_offset": measurement.offset,
                    "captured_at": measurement.captured_at_utc.isoformat(),
                    "representative_voltage_v": measurement.representative_voltage_v,
                    "reference_voltage_v": measurement.reference_voltage_v,
                    "absolute_error_v": measurement.absolute_error_v,
                    "statistics": {
                        "sample_count": statistics.sample_count,
                        "minimum_v": statistics.minimum_v,
                        "maximum_v": statistics.maximum_v,
                        "mean_v": statistics.mean_v,
                        "median_v": statistics.median_v,
                        "trimmed_mean_v": statistics.trimmed_mean_v,
                        "stddev_v": statistics.stddev_v,
                        "average_interval_ms": statistics.average_interval_ms,
                        "maximum_interval_ms": statistics.maximum_interval_ms,
                    },
                    "samples": [
                        {
                            "monotonic_ns": sample.monotonic_ns,
                            "wall_time_utc": sample.wall_time_utc.isoformat(),
                            "voltage_v": sample.voltage_v,
                            "sensor_id": sample.sensor_id,
                            "provider": sample.provider,
                        }
                        for sample in measurement.samples
                    ],
                }
            )
        results.append(
            {
                "physical_core_id": result.physical_core_id,
                "logical_cpu_ids": list(result.logical_cpu_ids),
                "quality_rank": result.quality_rank,
                "type": _core_type(result),
                "offset": result.calculated_offset,
                "measured_voltage_v": result.measured_voltage_v,
                "reference_voltage_v": result.reference_voltage_v,
                "voltage_delta_v": result.voltage_delta_v,
                "matched": result.matched,
                "status": result.status.value,
                "measurements": measurements,
            }
        )

    reference_result = next(
        (
            result
            for result in session.results
            if result.physical_core_id == session.reference_core_id
        ),
        None,
    )
    return {
        "schema_version": 1,
        "application": {"name": "CurveAlign", "version": __version__},
        "cpu": {
            "manufacturer": session.cpu.manufacturer,
            "model": session.cpu.model,
            "physical_cores": session.cpu.physical_core_count,
            "logical_processors": session.cpu.logical_processor_count,
            "smt_enabled": session.cpu.smt_enabled,
        },
        "session": {
            "id": session.session_id,
            "started_at": session.started_at_utc.isoformat(),
            "completed_at": session.completed_at_utc.isoformat(),
            "status": session.status,
            "user_stopped": session.status == "cancelled",
            "restored_all_cores_to_zero": session.restored_to_zero,
            "sensor_id": session.sensor_id,
            "core_ranking": list(session.core_ranking),
        },
        "configuration": configuration
        or {
            "boost_override_mhz": BOOST_OVERRIDE_MHZ,
            "minimum_offset": DEFAULT_SEARCH_MINIMUM_OFFSET,
            "maximum_offset": MAX_CO_OFFSET,
            "target_sample_interval_ms": int(SAMPLE_INTERVAL_SECONDS * 1000),
            "voltage_tolerance_v": DEFAULT_VOLTAGE_TOLERANCE_V,
            "load_percent": DEFAULT_LOAD_PERCENT,
        },
        "reference": {
            "physical_core_id": session.reference_core_id,
            "quality_rank": reference_result.quality_rank if reference_result else None,
            "offset": 0,
            "voltage_v": (
                session.reference_voltage_v if math.isfinite(session.reference_voltage_v) else None
            ),
        },
        "results": results,
        "disclaimer": (
            "Fixed-light-load voltage-alignment suggestion only; not a stability "
            "certification. CurveAlign 0.1 does not change Boost Clock Override or "
            "retain calculated offsets."
        ),
    }


def write_report_bundle(
    session: AlignmentSessionResult,
    output_directory: Path,
    *,
    configuration: dict[str, Any] | None = None,
) -> dict[str, Path]:
    """Write the versioned JSON, result CSV, candidate CSV, and raw sample CSV."""
    output_directory.mkdir(parents=True, exist_ok=True)
    paths = {
        "json": output_directory / "result.json",
        "results_csv": output_directory / "results.csv",
        "candidates_csv": output_directory / "candidates.csv",
        "samples_csv": output_directory / "samples.csv",
    }
    paths["json"].write_text(
        json.dumps(
            session_to_dict(session, configuration=configuration),
            indent=2,
            ensure_ascii=False,
            allow_nan=False,
        )
        + "\n",
        encoding="utf-8",
        newline="\n",
    )

    with paths["results_csv"].open("w", newline="", encoding="utf-8") as handle:
        writer = csv.DictWriter(
            handle,
            fieldnames=[
                "physical_core_id",
                "logical_cpu_ids",
                "quality_rank",
                "core_type",
                "calculated_offset",
                "reference_voltage_v",
                "measured_voltage_v",
                "voltage_delta_v",
                "matched",
                "status",
            ],
        )
        writer.writeheader()
        for result in session.results:
            writer.writerow(
                {
                    "physical_core_id": result.physical_core_id,
                    "logical_cpu_ids": ",".join(map(str, result.logical_cpu_ids)),
                    "quality_rank": result.quality_rank,
                    "core_type": _core_type(result),
                    "calculated_offset": result.calculated_offset,
                    "reference_voltage_v": result.reference_voltage_v,
                    "measured_voltage_v": result.measured_voltage_v,
                    "voltage_delta_v": result.voltage_delta_v,
                    "matched": str(result.matched).lower(),
                    "status": result.status.value,
                }
            )

    with paths["candidates_csv"].open("w", newline="", encoding="utf-8") as handle:
        fieldnames = [
            "core_id",
            "rank",
            "candidate_offset",
            "timestamp",
            "sample_count",
            "minimum_voltage_v",
            "maximum_voltage_v",
            "mean_voltage_v",
            "median_voltage_v",
            "trimmed_mean_voltage_v",
            "stddev_voltage_v",
            "average_interval_ms",
            "maximum_interval_ms",
            "absolute_error_v",
        ]
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for result in session.results:
            for measurement in result.measurements:
                stats = measurement.statistics
                writer.writerow(
                    {
                        "core_id": result.physical_core_id,
                        "rank": result.quality_rank,
                        "candidate_offset": measurement.offset,
                        "timestamp": measurement.captured_at_utc.isoformat(),
                        "sample_count": stats.sample_count,
                        "minimum_voltage_v": stats.minimum_v,
                        "maximum_voltage_v": stats.maximum_v,
                        "mean_voltage_v": stats.mean_v,
                        "median_voltage_v": stats.median_v,
                        "trimmed_mean_voltage_v": stats.trimmed_mean_v,
                        "stddev_voltage_v": stats.stddev_v,
                        "average_interval_ms": stats.average_interval_ms,
                        "maximum_interval_ms": stats.maximum_interval_ms,
                        "absolute_error_v": measurement.absolute_error_v,
                    }
                )

    with paths["samples_csv"].open("w", newline="", encoding="utf-8") as handle:
        fieldnames = [
            "core_id",
            "rank",
            "candidate_offset",
            "monotonic_ns",
            "wall_time_utc",
            "voltage_v",
            "sensor_id",
            "provider",
        ]
        writer = csv.DictWriter(handle, fieldnames=fieldnames)
        writer.writeheader()
        for result in session.results:
            for measurement in result.measurements:
                for sample in measurement.samples:
                    writer.writerow(
                        {
                            "core_id": result.physical_core_id,
                            "rank": result.quality_rank,
                            "candidate_offset": measurement.offset,
                            "monotonic_ns": sample.monotonic_ns,
                            "wall_time_utc": sample.wall_time_utc.isoformat(),
                            "voltage_v": sample.voltage_v,
                            "sensor_id": sample.sensor_id,
                            "provider": sample.provider,
                        }
                    )
    return paths
