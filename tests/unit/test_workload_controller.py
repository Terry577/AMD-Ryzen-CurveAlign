from curvealign.infrastructure.workload.controller import ExternalWorkloadController


def test_external_workload_controller_never_starts_or_stops_external_software() -> None:
    controller = ExternalWorkloadController()

    assert controller.is_running() is False
    controller.start(7)
    assert controller.is_running() is True
    controller.start(2)
    assert controller.is_running() is True
    controller.stop()
    assert controller.is_running() is False
