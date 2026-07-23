import csv
import sys
import time
from dataclasses import replace
from datetime import UTC, datetime, timedelta
from unittest.mock import patch

from curvealign.diagnostics.models import (
    AllLogicalWorkloadProbeResult,
    AllLogicalWorkloadSummary,
    CpuUsageSnapshot,
    DiagnosticStatus,
    LogicalProcessorLocation,
    PhysicalCoreInfo,
    ResponseStage,
    ResponseStageName,
    SensorBenchmarkSample,
    WindowsTopologySnapshot,
    WorkloadCycle,
    WorkloadProbeResult,
    WorkloadSummary,
)
from curvealign.diagnostics.system import SystemSnapshot
from curvealign.tools import (
    hardware_diagnostics,
    hwinfo_comparison,
    sensor_benchmark,
    sensor_response_probe,
    workload_probe,
)


def benchmark_samples(count: int = 10) -> list[SensorBenchmarkSample]:
    now = datetime(2026, 7, 23, tzinfo=UTC)
    base = time.perf_counter_ns()
    return [
        SensorBenchmarkSample(
            requested_at_ns=base + index * 150_000_000,
            received_at_ns=base + index * 150_000_000 + 1_000_000,
            helper_monotonic_ns=base + index * 150_000_000,
            wall_time_utc=now + timedelta(milliseconds=index * 150),
            sequence=index + 1,
            update_sequence=index + 1,
            voltage_v=1.2 + index * 0.001,
            changed=True,
        )
        for index in range(count)
    ]


def topology() -> WindowsTopologySnapshot:
    cores = tuple(
        PhysicalCoreInfo(
            physical_core_id=index,
            logical_processors=(
                LogicalProcessorLocation(index, 0, index),
                LogicalProcessorLocation(index + 8, 0, index + 8),
            ),
            efficiency_class=0,
            scheduling_class=None,
            smt_flag=True,
        )
        for index in range(8)
    )
    return WindowsTopologySnapshot(
        processor_group_count=1,
        active_processors_per_group=(16,),
        numa_nodes=(0,),
        physical_cores=cores,
        current_thread_group=0,
        current_thread_affinity_mask=0xFFFF,
        process_available_global_ids=tuple(range(16)),
        cppc_status="UNAVAILABLE",
        cppc_evidence=(),
    )


def workload_result() -> WorkloadProbeResult:
    cycles = tuple(
        WorkloadCycle(
            sequence=index + 1,
            started_ns=index * 100_000_000,
            ended_ns=(index + 1) * 100_000_000,
            busy_ns=5_000_000,
            sleep_ns=95_000_000,
            observed_group=0,
            observed_processor_number=0,
            affinity_held=True,
        )
        for index in range(4)
    )
    summary = WorkloadSummary(
        target_global_id=0,
        target_load_percent=5.0,
        target_mean_usage_percent=5.0,
        target_p95_usage_percent=6.0,
        sibling_mean_usage_percent=0.0,
        other_max_mean_usage_percent=1.0,
        actual_busy_ratio_percent=5.0,
        mean_period_ms=100.0,
        p95_period_ms=101.0,
        affinity_held=True,
        migration_count=0,
        status=DiagnosticStatus.PASS,
    )
    return WorkloadProbeResult(
        cycles,
        (CpuUsageSnapshot(1, tuple([5.0] + [0.0] * 15)),),
        summary,
    )


def all_logical_workload_result() -> AllLogicalWorkloadProbeResult:
    cycles_by_logical_cpu = {
        logical_id: tuple(
            WorkloadCycle(
                sequence=index + 1,
                started_ns=index * 100_000_000,
                ended_ns=(index + 1) * 100_000_000,
                busy_ns=5_000_000,
                sleep_ns=95_000_000,
                observed_group=0,
                observed_processor_number=logical_id,
                affinity_held=True,
            )
            for index in range(4)
        )
        for logical_id in range(16)
    }
    summary = AllLogicalWorkloadSummary(
        target_load_percent_per_logical=5.0,
        logical_processor_count=16,
        per_logical_busy_ratio_percent=dict.fromkeys(range(16), 5.0),
        per_logical_baseline_usage_percent=dict.fromkeys(range(16), 0.0),
        per_logical_mean_usage_percent=dict.fromkeys(range(16), 5.0),
        per_logical_load_delta_percent=dict.fromkeys(range(16), 5.0),
        mean_busy_ratio_percent=5.0,
        p95_busy_ratio_percent=5.0,
        mean_baseline_usage_percent=0.0,
        mean_usage_percent=5.0,
        mean_load_delta_percent=5.0,
        minimum_mean_usage_percent=5.0,
        maximum_mean_usage_percent=5.0,
        mean_period_ms=100.0,
        p95_period_ms=100.0,
        affinity_held=True,
        migration_count=0,
        status=DiagnosticStatus.PASS,
    )
    return AllLogicalWorkloadProbeResult(
        cycles_by_logical_cpu=cycles_by_logical_cpu,
        baseline_cpu_usage=(CpuUsageSnapshot(0, tuple([0.0] * 16)),),
        cpu_usage=(CpuUsageSnapshot(1, tuple([5.0] * 16)),),
        summary=summary,
    )


def test_sensor_benchmark_cli_writes_reports(tmp_path) -> None:
    class Client:
        def __init__(self, _path):
            pass

        def stream(self, *_args, **_kwargs):
            return benchmark_samples()

    output = tmp_path / "sensor"
    argv = [
        "sensor_benchmark",
        "--sensor-id",
        "candidate",
        "--sensor-helper",
        str(tmp_path / "helper.exe"),
        "--duration",
        "1",
        "--output",
        str(output),
    ]
    with (
        patch.object(sys, "argv", argv),
        patch.object(sensor_benchmark, "SensorHelperClient", Client),
    ):
        assert sensor_benchmark.main() == 0
    assert (output / "sensor-benchmark.csv").exists()
    assert (output / "sensor-benchmark-summary.json").exists()


def test_hwinfo_comparison_cli(tmp_path) -> None:
    curve = tmp_path / "curve.csv"
    manual = tmp_path / "manual.csv"
    with curve.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["wall_time_utc", "voltage_v"])
        for index, value in enumerate([1.2, 1.21, 1.20]):
            writer.writerow([f"2026-07-23T12:00:0{index}+00:00", value])
    with manual.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["timestamp", "hwinfo_voltage_v"])
        for index, value in enumerate([1.2, 1.21, 1.20]):
            writer.writerow([f"2026-07-23T12:00:0{index}+00:00", value])
    output = tmp_path / "comparison.json"
    argv = [
        "hwinfo_comparison",
        "--curvealign-csv",
        str(curve),
        "--hwinfo-csv",
        str(manual),
        "--output",
        str(output),
    ]
    with patch.object(sys, "argv", argv):
        assert hwinfo_comparison.main() == 0
    assert output.exists()


def test_workload_probe_cli_uses_first_thread_and_override(tmp_path) -> None:
    output = tmp_path / "workload"
    argv = [
        "workload_probe",
        "--physical-core",
        "0",
        "--logical-cpu",
        "8",
        "--duration",
        "1",
        "--output",
        str(output),
    ]
    with (
        patch.object(sys, "argv", argv),
        patch.object(workload_probe, "collect_windows_topology", return_value=topology()),
        patch.object(
            workload_probe,
            "run_workload_probe",
            return_value=workload_result(),
        ) as run,
    ):
        assert workload_probe.main() == 0
    assert run.call_args.args[0].global_id == 8
    assert (output / "workload-summary.json").exists()


def test_workload_probe_cli_defaults_to_all_logical_processors(tmp_path) -> None:
    output = tmp_path / "all-workload"
    argv = [
        "workload_probe",
        "--duration",
        "1",
        "--output",
        str(output),
    ]
    with (
        patch.object(sys, "argv", argv),
        patch.object(workload_probe, "collect_windows_topology", return_value=topology()),
        patch.object(
            workload_probe,
            "run_all_logical_workload_probe",
            return_value=all_logical_workload_result(),
        ) as run,
    ):
        assert workload_probe.main() == 0
    assert len(run.call_args.args[0]) == 16
    assert (output / "workload-summary.json").exists()


def test_unified_hardware_diagnostics_happy_read_only_path(tmp_path) -> None:
    class Helper:
        def __init__(self, _path):
            pass

        def enumerate_sensors(self):
            return [
                {
                    "sensor_id": "candidate",
                    "sensor_name": "CPU Core",
                    "voltage_candidate": True,
                }
            ]

        def stream(self, *_args, **_kwargs):
            return benchmark_samples()

    smu = {
        "write_attempted": False,
        "offsets": {"cli_logical_order": [0] * 8},
        "enabled_cores": {"statuses": {str(index): True for index in range(8)}},
    }
    system = SystemSnapshot(
        operating_system="Windows",
        release="11",
        version="test",
        architecture="AMD64",
        is_windows=True,
        windows_supported=True,
        is_administrator=True,
        cpu_vendor="AuthenticAMD",
        cpu_model="AMD Ryzen 7 9800X3D",
        is_amd=True,
    )
    output = tmp_path / "diagnostics"
    response = tmp_path / "response"
    response.mkdir()
    (response / "sensor-response.csv").write_text("sample\n", encoding="utf-8")
    (response / "sensor-response-summary.json").write_text(
        '{"status": "PASS"}\n',
        encoding="utf-8",
    )
    idle_refresh_unverified = replace(
        hardware_diagnostics.analyze_sensor_samples(
            benchmark_samples(),
            target_interval_ms=150,
        ),
        likely_refresh_interval_ms=590.0,
        refresh_status=DiagnosticStatus.UNVERIFIED,
    )
    argv = [
        "hardware_diagnostics",
        "--smu-exe",
        str(tmp_path / "smu.exe"),
        "--sensor-helper",
        str(tmp_path / "helper.exe"),
        "--sensor-id",
        "candidate",
        "--duration",
        "1",
        "--hwinfo-manual-confirmed",
        "--hwinfo-manual-notes",
        "User visually confirmed the trend.",
        "--sensor-response-dir",
        str(response),
        "--output",
        str(output),
    ]
    with (
        patch.object(sys, "argv", argv),
        patch.object(
            hardware_diagnostics,
            "collect_system_snapshot",
            return_value=system,
        ),
        patch.object(
            hardware_diagnostics,
            "collect_windows_topology",
            return_value=topology(),
        ),
        patch.object(hardware_diagnostics, "collect_probe", return_value=smu),
        patch.object(hardware_diagnostics, "SensorHelperClient", Helper),
        patch.object(
            hardware_diagnostics,
            "analyze_sensor_samples",
            return_value=idle_refresh_unverified,
        ),
        patch.object(
            hardware_diagnostics,
            "run_all_logical_workload_probe",
            return_value=all_logical_workload_result(),
        ),
    ):
        assert hardware_diagnostics.main() == 0
    report_directories = list(output.iterdir())
    assert len(report_directories) == 1
    report = report_directories[0]
    assert (report / "system.json").exists()
    assert (report / "cpu-topology.json").exists()
    assert (report / "smu-readonly.json").exists()
    summary = (report / "diagnostics-summary.md").read_text(encoding="utf-8")
    assert "| SMT mapping | PASS |" in summary
    assert "| SMU/Windows cross-mapping | UNVERIFIED |" in summary
    assert "| HWiNFO trend agreement | PASS |" in summary
    assert "| Underlying refresh speed | PASS |" in summary
    assert "accepted with completed A-E dynamic response PASS" in summary
    assert (report / "sensor-response.csv").read_text(encoding="utf-8") == "sample\n"
    assert "PHASE_0_INCOMPLETE" in summary


def test_dynamic_response_only_resolves_unverified_refresh() -> None:
    response = {"status": "PASS"}
    assert (
        hardware_diagnostics._refresh_status_with_dynamic_response(
            DiagnosticStatus.UNVERIFIED,
            response,
        )
        is DiagnosticStatus.PASS
    )
    assert (
        hardware_diagnostics._refresh_status_with_dynamic_response(
            DiagnosticStatus.FAIL,
            response,
        )
        is DiagnosticStatus.FAIL
    )
    assert (
        hardware_diagnostics._refresh_status_with_dynamic_response(
            DiagnosticStatus.UNVERIFIED,
            {"status": "FAIL"},
        )
        is DiagnosticStatus.UNVERIFIED
    )


def test_sensor_response_cli_runs_all_five_mock_stages(tmp_path) -> None:
    original_sleep = time.sleep

    class Client:
        def __init__(self, _path):
            pass

        def stream(self, *_args, **_kwargs):
            result = []
            for index in range(40):
                now_ns = time.perf_counter_ns()
                result.append(
                    SensorBenchmarkSample(
                        requested_at_ns=now_ns,
                        received_at_ns=now_ns,
                        helper_monotonic_ns=now_ns,
                        wall_time_utc=datetime.now(UTC),
                        sequence=index + 1,
                        update_sequence=index + 1,
                        voltage_v=1.2 + (index % 5) * 0.002,
                        changed=True,
                    )
                )
                original_sleep(0.002)
            return result

    stages = tuple(
        ResponseStage(name, 0.01, load)
        for name, load in (
            (ResponseStageName.IDLE_A, 0.0),
            (ResponseStageName.LOAD_5, 5.0),
            (ResponseStageName.IDLE_C, 0.0),
            (ResponseStageName.LOAD_10, 10.0),
            (ResponseStageName.IDLE_E, 0.0),
        )
    )

    def idle(_duration):
        original_sleep(0.01)
        return [CpuUsageSnapshot(time.perf_counter_ns(), tuple([1.0] * 16))]

    def workload(*_args, **_kwargs):
        original_sleep(0.01)
        result = all_logical_workload_result()
        return AllLogicalWorkloadProbeResult(
            cycles_by_logical_cpu=result.cycles_by_logical_cpu,
            baseline_cpu_usage=(CpuUsageSnapshot(time.perf_counter_ns(), tuple([0.0] * 16)),),
            cpu_usage=(CpuUsageSnapshot(time.perf_counter_ns(), tuple([5.0] * 16)),),
            summary=result.summary,
        )

    output = tmp_path / "response"
    argv = [
        "sensor_response_probe",
        "--sensor-id",
        "candidate",
        "--output",
        str(output),
    ]
    with (
        patch.object(sys, "argv", argv),
        patch.object(
            sensor_response_probe,
            "collect_windows_topology",
            return_value=topology(),
        ),
        patch.object(sensor_response_probe, "SensorHelperClient", Client),
        patch.object(
            sensor_response_probe,
            "default_response_stages",
            return_value=stages,
        ),
        patch.object(sensor_response_probe, "_sample_idle", side_effect=idle),
        patch.object(
            sensor_response_probe,
            "run_all_logical_workload_probe",
            side_effect=workload,
        ),
        patch.object(sensor_response_probe.time, "sleep", lambda _seconds: None),
    ):
        assert sensor_response_probe.main() == 0
    assert (output / "sensor-response.csv").exists()
    assert (output / "sensor-response-summary.json").exists()
