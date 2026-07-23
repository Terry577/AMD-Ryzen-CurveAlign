from curvealign.diagnostics.models import (
    DiagnosticStatus,
    ResponseStage,
    ResponseStageName,
    SensorResponseSample,
)
from curvealign.diagnostics.response import (
    analyze_sensor_response,
    default_response_stages,
    stage_at_elapsed,
)


def response_samples(changing: bool = True) -> list[SensorResponseSample]:
    values = {
        ResponseStageName.IDLE_A: 1.20,
        ResponseStageName.LOAD_5: 1.21 if changing else 1.20,
        ResponseStageName.IDLE_C: 1.20,
        ResponseStageName.LOAD_10: 1.22 if changing else 1.20,
        ResponseStageName.IDLE_E: 1.20,
    }
    result = []
    timestamp = 0
    sequence = 0
    for stage in ResponseStageName:
        for index in range(3):
            timestamp += 150_000_000
            sequence += 1
            result.append(
                SensorResponseSample(
                    monotonic_ns=timestamp,
                    stage=stage,
                    voltage_v=values[stage] + index * 0.0001,
                    target_cpu_usage_percent=5.0,
                    sensor_sequence=sequence,
                    sensor_update_sequence=sequence,
                )
            )
    return result


def test_required_response_stage_state_machine() -> None:
    stages = default_response_stages()
    assert stage_at_elapsed(stages, 0) is ResponseStageName.IDLE_A
    assert stage_at_elapsed(stages, 10) is ResponseStageName.LOAD_5
    assert stage_at_elapsed(stages, 69.9) is ResponseStageName.IDLE_E
    assert stage_at_elapsed(stages, 70) is None
    assert stage_at_elapsed(stages, -1) is None
    invalid = [ResponseStage(ResponseStageName.IDLE_A, 0, 0)]
    try:
        stage_at_elapsed(invalid, 0)
    except ValueError:
        pass
    else:
        raise AssertionError("invalid stage should fail")


def test_dynamic_response_and_fixed_sensor_statuses() -> None:
    passed = analyze_sensor_response(response_samples())
    assert passed.status is DiagnosticStatus.PASS
    assert passed.load_5_response_latency_ms == 0.0
    assert passed.load_10_response_latency_ms == 0.0

    fixed = analyze_sensor_response(response_samples(False))
    assert fixed.status is DiagnosticStatus.UNVERIFIED
    assert fixed.longest_unchanged_run >= 1
    assert analyze_sensor_response([]).status is DiagnosticStatus.FAIL
