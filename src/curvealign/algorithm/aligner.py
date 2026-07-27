"""Hardware-independent per-core voltage alignment engine."""

import math
import time
from collections.abc import Callable
from dataclasses import replace
from datetime import UTC, datetime
from uuid import uuid4

from curvealign.algorithm.limits import (
    candidate_offsets,
    validate_fmax_mhz,
    validate_offsets,
)
from curvealign.algorithm.matching import (
    crossed_reference,
    is_voltage_match,
    select_nearest_candidate,
    voltage_error,
)
from curvealign.algorithm.sampling import calculate_voltage_statistics
from curvealign.algorithm.voltage_profiles import (
    following_target_voltage,
    next_lower_target_voltage,
)
from curvealign.application.cancellation import CancellationToken
from curvealign.application.controller import restore_all_cores_to_zero, restore_fmax
from curvealign.application.state_machine import SessionStateMachine
from curvealign.config.schema import AlgorithmSettings, SamplingSettings
from curvealign.domain.enums import MatchStatus, SessionState
from curvealign.domain.errors import (
    BackendError,
    CancellationRequested,
    MeasurementUnstableError,
)
from curvealign.domain.models import (
    AlignmentSessionResult,
    CandidateMeasurement,
    CoreAlignmentResult,
    CpuInfo,
    RankedCore,
    VoltageProfileCoreResult,
    VoltageProfileResult,
    VoltageSample,
)
from curvealign.domain.protocols import (
    CoreRankingProvider,
    CurveOptimizerBackend,
    FrequencyLimitBackend,
    VoltageProvider,
    WorkloadController,
)


class AlignmentEngine:
    """Run the v0.1 alignment algorithm exclusively through injected ports."""

    def __init__(
        self,
        *,
        backend: CurveOptimizerBackend,
        voltage_provider: VoltageProvider,
        workload: WorkloadController,
        ranking_provider: CoreRankingProvider,
        cpu_info: CpuInfo,
        algorithm: AlgorithmSettings | None = None,
        sampling: SamplingSettings | None = None,
        cancellation: CancellationToken | None = None,
        settle: Callable[[float], None] | None = None,
        event_callback: Callable[[str, dict[str, object]], None] | None = None,
        target_decision_callback: Callable[[float, float], bool] | None = None,
        fmax_backend: FrequencyLimitBackend | None = None,
        target_fmax_mhz: int | None = None,
    ) -> None:
        self._backend = backend
        self._voltage_provider = voltage_provider
        self._workload = workload
        self._ranking_provider = ranking_provider
        self._cpu_info = cpu_info
        self._algorithm = algorithm or AlgorithmSettings()
        self._sampling = sampling or SamplingSettings()
        self._cancellation = cancellation or CancellationToken()
        self._settle_override = settle
        self._event_callback = event_callback
        self._target_decision_callback = target_decision_callback
        self._fmax_backend = fmax_backend
        self._target_fmax_mhz = (
            validate_fmax_mhz(target_fmax_mhz) if target_fmax_mhz is not None else None
        )
        if self._target_fmax_mhz is not None and self._fmax_backend is None:
            raise ValueError("an FMax backend is required when a target FMax is configured")
        self.state_machine = SessionStateMachine()

    def set_event_callback(
        self,
        callback: Callable[[str, dict[str, object]], None] | None,
    ) -> None:
        """Attach or replace the product event callback before a run."""
        self._event_callback = callback

    def request_cancel(self) -> None:
        """Request cooperative cancellation."""
        self._cancellation.cancel()

    def set_target_decision_callback(
        self,
        callback: Callable[[float, float], bool] | None,
    ) -> None:
        """Attach the UI/headless decision used between completed voltage targets."""
        self._target_decision_callback = callback

    def run(self, sensor_id: str) -> AlignmentSessionResult:
        """Execute one complete session and restore every core to zero before returning."""
        started = datetime.now(UTC)
        session_id = str(uuid4())
        results: list[CoreAlignmentResult] = []
        failed = False
        cancelled = False
        provider_initialized = False
        caught_error: Exception | None = None
        ranking: list[RankedCore] = []
        reference_core: RankedCore | None = None
        reference_v = math.nan
        restored_to_zero = False
        original_fmax_mhz: int | None = None
        test_fmax_mhz: int | None = None
        fmax_restore_required = False
        restored_fmax = self._target_fmax_mhz is None
        voltage_profiles: list[VoltageProfileResult] = []

        self._transition(SessionState.PREFLIGHT)
        try:
            topology = self._backend.get_enabled_core_mapping()
            self._transition(SessionState.SAVING_INITIAL_STATE)
            initial_offsets = validate_offsets(self._backend.get_offsets())
            if set(initial_offsets) != set(topology.physical_core_ids):
                raise BackendError("backend did not return every physical core offset")
            if self._target_fmax_mhz is not None:
                assert self._fmax_backend is not None
                original_fmax_mhz = validate_fmax_mhz(self._fmax_backend.get_fmax())
                test_fmax_mhz = self._target_fmax_mhz
                self._emit(
                    "fmax_saved",
                    original_fmax_mhz=original_fmax_mhz,
                    target_fmax_mhz=test_fmax_mhz,
                )
                if test_fmax_mhz != original_fmax_mhz:
                    fmax_restore_required = True
                    self._fmax_backend.set_fmax(test_fmax_mhz)
                    applied_fmax_mhz = validate_fmax_mhz(self._fmax_backend.get_fmax())
                    if applied_fmax_mhz != test_fmax_mhz:
                        raise BackendError(
                            f"FMax write verification expected {test_fmax_mhz} MHz "
                            f"but read {applied_fmax_mhz} MHz"
                        )
                self._emit(
                    "fmax_applied",
                    original_fmax_mhz=original_fmax_mhz,
                    target_fmax_mhz=test_fmax_mhz,
                )

            self._transition(SessionState.RESETTING_TO_ZERO)
            self._write_and_verify(dict.fromkeys(topology.physical_core_ids, 0))

            self._transition(SessionState.STARTING_SENSOR)
            self._voltage_provider.initialize()
            provider_initialized = True
            self._voltage_provider.select_sensor(sensor_id)
            self._transition(SessionState.CALIBRATING_SENSOR)

            ranking = self._validate_ranking(
                self._ranking_provider.get_ranked_physical_cores(),
                topology.physical_core_ids,
            )
            self._transition(SessionState.RANKING_CORES)

            self._transition(SessionState.STARTING_WORKLOAD)
            self._workload.start(ranking[0].logical_cpu_ids[0])
            self._emit("workload_started")
            self._transition(SessionState.MEASURING_REFERENCE)
            baseline_measurements: dict[int, CandidateMeasurement] = {}
            for scanned_index, ranked_core in enumerate(ranking, start=1):
                self._cancellation.raise_if_cancelled()
                self._workload.start(ranked_core.logical_cpu_ids[0])
                self._emit(
                    "core_started",
                    core_id=ranked_core.physical_core_id,
                    rank=ranked_core.rank,
                    total_cores=len(ranking),
                )
                self._emit(
                    "candidate_started",
                    core_id=ranked_core.physical_core_id,
                    offset=0,
                    reference_voltage_v=0.0,
                )
                baseline = dict.fromkeys(
                    topology.physical_core_ids,
                    self._algorithm.minimum_offset,
                )
                baseline[ranked_core.physical_core_id] = 0
                self._write_and_verify(baseline)
                self._wait(self._algorithm.settle_time_seconds)
                measurement = self._measure_baseline(ranked_core.physical_core_id)
                baseline_measurements[ranked_core.physical_core_id] = measurement
                self._emit(
                    "baseline_completed",
                    core_id=ranked_core.physical_core_id,
                    voltage_v=measurement.representative_voltage_v,
                    scanned_cores=scanned_index,
                    total_cores=len(ranking),
                )

            reference_core = self._select_reference_core(
                ranking,
                baseline_measurements,
                self._algorithm.voltage_tolerance_v,
            )
            input_rank_by_core = {core.physical_core_id: core.rank for core in ranking}
            if self._algorithm.use_measured_ranking:
                ranking = self._rank_by_measured_voltage(ranking, baseline_measurements)
                reference_core = ranking[0]
                self._emit(
                    "ranking_updated",
                    ranking=[core.physical_core_id for core in ranking],
                    baseline_voltages={
                        core.physical_core_id: baseline_measurements[
                            core.physical_core_id
                        ].representative_voltage_v
                        for core in ranking
                    },
                    source="measured_voltage",
                )
            reference_measurement = self._with_reference(
                baseline_measurements[reference_core.physical_core_id],
                baseline_measurements[reference_core.physical_core_id].representative_voltage_v,
            )
            reference_v = reference_measurement.representative_voltage_v
            self._emit(
                "reference_selected",
                core_id=reference_core.physical_core_id,
                voltage_v=reference_v,
                original_rank=input_rank_by_core[reference_core.physical_core_id],
                measurement_windows=2,
                sample_count=reference_measurement.statistics.sample_count,
                estimator="10_percent_trimmed_mean",
            )
            self._transition(SessionState.SAVING_RESULT)

            inherited_start_offset = 0
            for completed_index, ranked_core in enumerate(ranking, start=1):
                self._cancellation.raise_if_cancelled()
                if ranked_core.physical_core_id == reference_core.physical_core_id:
                    self._emit(
                        "core_started",
                        core_id=ranked_core.physical_core_id,
                        rank=ranked_core.rank,
                        total_cores=len(ranking),
                    )
                    result = self._zero_offset_result(
                        ranked_core,
                        reference_measurement,
                    )
                else:
                    self._emit(
                        "core_started",
                        core_id=ranked_core.physical_core_id,
                        rank=ranked_core.rank,
                        total_cores=len(ranking),
                    )
                    self._workload.start(ranked_core.logical_cpu_ids[0])
                    self._transition(SessionState.TESTING_CORE)
                    result = self._align_core(
                        ranked_core,
                        topology.physical_core_ids,
                        reference_v,
                        start_offset=(
                            inherited_start_offset if self._algorithm.use_measured_ranking else 0
                        ),
                    )
                    self._transition(SessionState.SAVING_RESULT)
                if self._algorithm.use_measured_ranking:
                    inherited_start_offset = result.calculated_offset
                results.append(result)
                self._emit(
                    "core_completed",
                    core_id=ranked_core.physical_core_id,
                    result_offset=result.calculated_offset,
                    status=result.status.value,
                    measured_voltage_v=result.measured_voltage_v,
                    reference_voltage_v=result.reference_voltage_v,
                    voltage_delta_v=result.voltage_delta_v,
                    completed_cores=completed_index,
                    total_cores=len(ranking),
                )

            if self._algorithm.enable_voltage_limit_test:
                voltage_profiles = self._run_voltage_limit_test(
                    ranking,
                    results,
                    topology.physical_core_ids,
                    reference_core,
                )

        except CancellationRequested:
            cancelled = True
        except Exception as exc:
            failed = True
            caught_error = exc
        finally:
            cleanup_error: Exception | None = None
            try:
                self._workload.stop()
            except Exception as exc:
                cleanup_error = exc
            if self.state_machine.state not in {
                SessionState.RESTORING_ZERO,
                SessionState.COMPLETED,
                SessionState.CANCELLED,
                SessionState.FAILED,
            }:
                self._transition(SessionState.RESTORING_ZERO)
            self._emit("restore_started")
            restore_error: Exception | None = None
            try:
                restore = restore_all_cores_to_zero(self._backend)
                restored_to_zero = restore.success
                if not restore.success:
                    raise BackendError(restore.error or "unknown restoration failure")
            except Exception as exc:
                restore_error = exc
                failed = True
            fmax_restore_error: Exception | None = None
            if original_fmax_mhz is not None and self._fmax_backend is not None:
                self._emit(
                    "fmax_restore_started",
                    original_fmax_mhz=original_fmax_mhz,
                    target_fmax_mhz=test_fmax_mhz,
                )
                try:
                    if fmax_restore_required:
                        fmax_restore = restore_fmax(
                            self._fmax_backend,
                            original_fmax_mhz,
                        )
                        restored_fmax = fmax_restore.success
                        if not fmax_restore.success:
                            raise BackendError(
                                fmax_restore.error or "unknown FMax restoration failure"
                            )
                    else:
                        current_fmax_mhz = validate_fmax_mhz(self._fmax_backend.get_fmax())
                        if current_fmax_mhz == original_fmax_mhz:
                            restored_fmax = True
                        else:
                            fmax_restore = restore_fmax(
                                self._fmax_backend,
                                original_fmax_mhz,
                            )
                            restored_fmax = fmax_restore.success
                            if not restored_fmax:
                                raise BackendError(
                                    fmax_restore.error or "unknown FMax restoration failure"
                                )
                except Exception as exc:
                    fmax_restore_error = exc
                    failed = True
                self._emit(
                    "fmax_restore_completed",
                    success=restored_fmax,
                    original_fmax_mhz=original_fmax_mhz,
                )
            try:
                if provider_initialized:
                    self._voltage_provider.close()
            except Exception as exc:
                cleanup_error = cleanup_error or exc
                failed = True
            self._emit("restore_completed", success=restored_to_zero)
            if restore_error is not None or fmax_restore_error is not None:
                self._transition(SessionState.FAILED)
                failures = []
                if restore_error is not None:
                    failures.append("all-core CO=0")
                if fmax_restore_error is not None:
                    failures.append(f"FMax={original_fmax_mhz} MHz")
                primary_error = restore_error or fmax_restore_error
                raise BackendError(
                    "failed to restore session hardware state: " + ", ".join(failures)
                ) from primary_error
            if cleanup_error is not None and caught_error is None:
                caught_error = cleanup_error
                failed = True
            if cancelled:
                self._transition(SessionState.CANCELLED)
            elif failed:
                self._transition(SessionState.FAILED)

        if caught_error is not None:
            raise caught_error
        completed = datetime.now(UTC)
        if not cancelled:
            self._transition(SessionState.EXPORTING)
            self._transition(SessionState.COMPLETED)
        status = "cancelled" if cancelled else "completed"
        return AlignmentSessionResult(
            session_id=session_id,
            cpu=self._cpu_info,
            started_at_utc=started,
            completed_at_utc=completed,
            reference_core_id=(reference_core.physical_core_id if reference_core else -1),
            reference_voltage_v=reference_v,
            results=tuple(results),
            status=status,
            sensor_id=sensor_id,
            core_ranking=tuple(core.physical_core_id for core in ranking),
            restored_to_zero=restored_to_zero,
            original_fmax_mhz=original_fmax_mhz,
            test_fmax_mhz=test_fmax_mhz,
            restored_fmax=restored_fmax,
            voltage_profiles=tuple(voltage_profiles),
        )

    def _run_voltage_limit_test(
        self,
        ranking: list[RankedCore],
        alignment_results: list[CoreAlignmentResult],
        physical_core_ids: tuple[int, ...],
        reference_core: RankedCore,
    ) -> list[VoltageProfileResult]:
        """Measure default CO, choose a 50 mV first target, then use 20 mV steps."""
        default_offsets = {
            result.physical_core_id: result.calculated_offset for result in alignment_results
        }
        self._emit("default_profile_started", offsets=dict(sorted(default_offsets.items())))
        self._write_and_verify(default_offsets)
        self._workload.start(reference_core.logical_cpu_ids[0])
        self._wait(self._algorithm.settle_time_seconds)
        default_measurement = self._measure_baseline(reference_core.physical_core_id)
        default_voltage_v = default_measurement.representative_voltage_v
        alignment_by_core = {result.physical_core_id: result for result in alignment_results}
        default_results = tuple(
            VoltageProfileCoreResult(
                physical_core_id=core.physical_core_id,
                offset=default_offsets[core.physical_core_id],
                measured_voltage_v=(
                    default_voltage_v
                    if core.physical_core_id == reference_core.physical_core_id
                    else alignment_by_core[core.physical_core_id].measured_voltage_v
                ),
                target_voltage_v=default_voltage_v,
                voltage_delta_v=(
                    0.0
                    if core.physical_core_id == reference_core.physical_core_id
                    else alignment_by_core[core.physical_core_id].measured_voltage_v
                    - default_voltage_v
                ),
                status=alignment_by_core[core.physical_core_id].status,
                measurements=(
                    (default_measurement,)
                    if core.physical_core_id == reference_core.physical_core_id
                    else ()
                ),
            )
            for core in ranking
        )
        default_profile = VoltageProfileResult(
            target_voltage_v=default_voltage_v,
            is_default_profile=True,
            results=default_results,
            completed_at_utc=datetime.now(UTC),
        )
        profiles = [default_profile]
        self._emit("voltage_profile_completed", profile=default_profile)

        target_voltage_v = next_lower_target_voltage(default_voltage_v)
        previous_profile = default_profile
        starting_voltages: dict[int, float] | None = {
            result.physical_core_id: result.measured_voltage_v for result in alignment_results
        }
        while True:
            self._cancellation.raise_if_cancelled()
            profile = self._measure_target_profile(
                ranking,
                physical_core_ids,
                previous_profile,
                target_voltage_v,
                starting_voltages=starting_voltages,
            )
            starting_voltages = None
            profiles.append(profile)
            self._emit("voltage_profile_completed", profile=profile)
            if all(result.offset == self._algorithm.minimum_offset for result in profile.results):
                self._emit(
                    "voltage_limit_test_exhausted",
                    target_voltage_v=target_voltage_v,
                )
                break
            next_target_v = following_target_voltage(target_voltage_v)
            callback = self._target_decision_callback
            if callback is None or not callback(target_voltage_v, next_target_v):
                self._emit(
                    "voltage_limit_test_stopped",
                    completed_target_voltage_v=target_voltage_v,
                    next_target_voltage_v=next_target_v,
                )
                break
            previous_profile = profile
            target_voltage_v = next_target_v
        return profiles

    def _measure_target_profile(
        self,
        ranking: list[RankedCore],
        physical_core_ids: tuple[int, ...],
        previous_profile: VoltageProfileResult,
        target_voltage_v: float,
        *,
        starting_voltages: dict[int, float] | None = None,
    ) -> VoltageProfileResult:
        """Search one target while holding every non-tested core at the user floor."""
        previous_by_core = {result.physical_core_id: result for result in previous_profile.results}
        floor_layout = dict.fromkeys(
            physical_core_ids,
            self._algorithm.minimum_offset,
        )
        results: list[VoltageProfileCoreResult] = []
        self._emit(
            "voltage_profile_started",
            target_voltage_v=target_voltage_v,
            offsets=dict(sorted(floor_layout.items())),
        )
        self._write_and_verify(floor_layout)
        inherited_start_offset: int | None = None
        for completed, ranked_core in enumerate(ranking, start=1):
            self._cancellation.raise_if_cancelled()
            previous = previous_by_core[ranked_core.physical_core_id]
            own_start_offset = max(
                self._algorithm.minimum_offset,
                previous.offset - 1,
            )
            if inherited_start_offset is None:
                using_inherited_start = False
                search_start_offset = own_start_offset
            else:
                using_inherited_start = True
                search_start_offset = inherited_start_offset
            result = self._search_target_profile_core(
                ranked_core,
                physical_core_ids,
                previous,
                target_voltage_v,
                start_offset=search_start_offset,
                fallback_offset=previous.offset,
                inherited_start=using_inherited_start,
                previous_voltage_v=(
                    starting_voltages[ranked_core.physical_core_id]
                    if starting_voltages is not None
                    else previous.measured_voltage_v
                ),
            )
            results.append(result)
            inherited_start_offset = result.offset
            self._emit(
                "voltage_profile_core_completed",
                target_voltage_v=target_voltage_v,
                core_id=result.physical_core_id,
                result_offset=result.offset,
                measured_voltage_v=result.measured_voltage_v,
                status=result.status.value,
                completed_cores=completed,
                total_cores=len(ranking),
            )
        return VoltageProfileResult(
            target_voltage_v=target_voltage_v,
            is_default_profile=False,
            results=tuple(results),
            completed_at_utc=datetime.now(UTC),
        )

    def _search_target_profile_core(
        self,
        ranked_core: RankedCore,
        physical_core_ids: tuple[int, ...],
        previous: VoltageProfileCoreResult,
        target_voltage_v: float,
        *,
        start_offset: int,
        fallback_offset: int,
        inherited_start: bool,
        previous_voltage_v: float | None,
    ) -> VoltageProfileCoreResult:
        """Lower one core from its previous profile until the new target is reached."""
        minimum = self._algorithm.minimum_offset
        if previous.offset <= minimum:
            return VoltageProfileCoreResult(
                physical_core_id=ranked_core.physical_core_id,
                offset=previous.offset,
                measured_voltage_v=previous_voltage_v,
                target_voltage_v=target_voltage_v,
                voltage_delta_v=(
                    previous_voltage_v - target_voltage_v
                    if previous_voltage_v is not None
                    else None
                ),
                status=MatchStatus.LIMIT_REACHED,
                measurements=(),
            )

        measurements: list[CandidateMeasurement] = []
        selected_offset = previous.offset
        selected_voltage = previous_voltage_v
        selected_status = MatchStatus.NEAREST_MATCH
        previous_offset = previous.offset
        previous_voltage = previous_voltage_v
        last_applied_offset = previous.offset
        self._workload.start(ranked_core.logical_cpu_ids[0])

        offsets = list(candidate_offsets(minimum, start_offset=start_offset))
        offset_index = 0
        inherited_shortcut_active = inherited_start and start_offset != fallback_offset
        while offset_index < len(offsets):
            offset = offsets[offset_index]
            offset_index += 1
            self._cancellation.raise_if_cancelled()
            self._emit(
                "profile_candidate_started",
                target_voltage_v=target_voltage_v,
                core_id=ranked_core.physical_core_id,
                offset=offset,
            )
            candidate_layout = dict.fromkeys(
                physical_core_ids,
                minimum,
            )
            candidate_layout[ranked_core.physical_core_id] = offset
            self._write_and_verify(candidate_layout)
            last_applied_offset = offset
            self._wait(self._algorithm.settle_time_seconds)
            measurement = self._measure_candidate(
                ranked_core.physical_core_id,
                offset,
                target_voltage_v,
            )
            measurements.append(measurement)
            voltage = measurement.representative_voltage_v

            if (
                inherited_shortcut_active
                and len(measurements) == 1
                and voltage < target_voltage_v - self._algorithm.voltage_tolerance_v
            ):
                self._emit(
                    "profile_inherited_start_rejected",
                    core_id=ranked_core.physical_core_id,
                    inherited_offset=start_offset,
                    fallback_offset=fallback_offset,
                    measured_voltage_v=voltage,
                    target_voltage_v=target_voltage_v,
                )
                offsets = list(
                    candidate_offsets(
                        minimum,
                        start_offset=fallback_offset,
                    )
                )
                offset_index = 0
                inherited_shortcut_active = False
                previous_offset = previous.offset
                previous_voltage = previous_voltage_v
                selected_offset = previous.offset
                selected_voltage = previous_voltage_v
                continue
            if is_voltage_match(
                voltage,
                target_voltage_v,
                self._algorithm.voltage_tolerance_v,
            ):
                selected_offset = offset
                selected_voltage = voltage
                selected_status = MatchStatus.MATCHED
                break
            if voltage < target_voltage_v:
                current_error = voltage_error(voltage, target_voltage_v)
                previous_error = (
                    voltage_error(previous_voltage, target_voltage_v)
                    if previous_voltage is not None
                    else math.inf
                )
                if previous_error <= current_error:
                    selected_offset = previous_offset
                    selected_voltage = previous_voltage
                else:
                    selected_offset = offset
                    selected_voltage = voltage
                selected_status = MatchStatus.NEAREST_MATCH
                break
            selected_offset = offset
            selected_voltage = voltage
            previous_offset = offset
            previous_voltage = voltage
            if offset == minimum:
                selected_status = MatchStatus.LIMIT_REACHED
                break

        if selected_offset != last_applied_offset:
            selected_layout = dict.fromkeys(
                physical_core_ids,
                minimum,
            )
            selected_layout[ranked_core.physical_core_id] = selected_offset
            self._write_and_verify(selected_layout)
            self._wait(self._algorithm.settle_time_seconds)
        return VoltageProfileCoreResult(
            physical_core_id=ranked_core.physical_core_id,
            offset=selected_offset,
            measured_voltage_v=selected_voltage,
            target_voltage_v=target_voltage_v,
            voltage_delta_v=(
                selected_voltage - target_voltage_v if selected_voltage is not None else None
            ),
            status=selected_status,
            measurements=tuple(measurements),
        )

    def _align_core(
        self,
        ranked_core: RankedCore,
        physical_core_ids: tuple[int, ...],
        reference_v: float,
        *,
        start_offset: int = 0,
    ) -> CoreAlignmentResult:
        measurements: list[CandidateMeasurement] = []
        search_measurements: list[CandidateMeasurement] = []
        selected: CandidateMeasurement | None = None
        status = MatchStatus.FAILED
        candidate_baseline = dict.fromkeys(
            physical_core_ids,
            self._algorithm.minimum_offset,
        )

        self._workload.start(ranked_core.logical_cpu_ids[0])
        offsets = list(
            candidate_offsets(
                self._algorithm.minimum_offset,
                start_offset=start_offset,
            )
        )
        offset_index = 0
        inherited_start_active = start_offset < 0
        while offset_index < len(offsets):
            offset = offsets[offset_index]
            offset_index += 1
            self._cancellation.raise_if_cancelled()
            self._emit(
                "candidate_started",
                core_id=ranked_core.physical_core_id,
                offset=offset,
                reference_voltage_v=reference_v,
            )
            if inherited_start_active and len(measurements) == 0:
                self._emit(
                    "inherited_start_used",
                    core_id=ranked_core.physical_core_id,
                    inherited_offset=start_offset,
                )
            self._transition(SessionState.APPLYING_CANDIDATE)
            candidate_layout = dict(candidate_baseline)
            candidate_layout[ranked_core.physical_core_id] = offset
            self._write_and_verify(candidate_layout)
            self._transition(SessionState.SETTLING)
            self._wait(self._algorithm.settle_time_seconds)
            self._transition(SessionState.SAMPLING)
            measurement = self._measure_candidate(
                ranked_core.physical_core_id,
                offset,
                reference_v,
            )
            measurements.append(measurement)
            search_measurements.append(measurement)
            self._transition(SessionState.EVALUATING)

            if (
                len(search_measurements) == 1
                and inherited_start_active
                and measurement.representative_voltage_v
                < reference_v - self._algorithm.voltage_tolerance_v
            ):
                self._emit(
                    "inherited_start_reversed",
                    core_id=ranked_core.physical_core_id,
                    inherited_offset=start_offset,
                    measured_voltage_v=measurement.representative_voltage_v,
                    reference_voltage_v=reference_v,
                )
                offsets = list(range(start_offset + 1, 1))
                offset_index = 0
                inherited_start_active = False
                continue
            if (
                offset == 0
                and measurement.representative_voltage_v
                < reference_v - self._algorithm.voltage_tolerance_v
            ):
                selected = measurement
                status = MatchStatus.MEASUREMENT_UNSTABLE
                break
            if is_voltage_match(
                measurement.representative_voltage_v,
                reference_v,
                self._algorithm.voltage_tolerance_v,
            ):
                selected = measurement
                status = MatchStatus.MATCHED
                break
            if len(search_measurements) >= 2 and crossed_reference(
                search_measurements[-2],
                measurement,
            ):
                selected = select_nearest_candidate(search_measurements[-2:])
                status = MatchStatus.NEAREST_MATCH
                break
            if offset == self._algorithm.minimum_offset:
                if (
                    measurement.representative_voltage_v
                    > reference_v + self._algorithm.voltage_tolerance_v
                ):
                    selected = measurement
                    status = MatchStatus.LIMIT_REACHED
                else:
                    selected = select_nearest_candidate(search_measurements)
                    status = MatchStatus.NEAREST_MATCH
                break

        if selected is None:
            raise RuntimeError("alignment search exhausted without a selected candidate")
        matched = status is MatchStatus.MATCHED
        return CoreAlignmentResult(
            physical_core_id=ranked_core.physical_core_id,
            logical_cpu_ids=ranked_core.logical_cpu_ids,
            quality_rank=ranked_core.rank,
            is_gold_core=ranked_core.is_gold_core,
            is_silver_core=ranked_core.is_silver_core,
            calculated_offset=selected.offset,
            measured_voltage_v=selected.representative_voltage_v,
            reference_voltage_v=selected.reference_voltage_v,
            voltage_delta_v=(selected.representative_voltage_v - selected.reference_voltage_v),
            matched=matched,
            status=status,
            measurements=tuple(measurements),
        )

    def _measure_candidate(
        self,
        physical_core_id: int,
        offset: int,
        reference_v: float,
    ) -> CandidateMeasurement:
        sample_count = max(
            self._algorithm.minimum_valid_samples,
            math.ceil(
                self._algorithm.sample_window_seconds / self._sampling.target_interval_seconds
            )
            + 1,
        )
        statistics = None
        samples: tuple[VoltageSample, ...] = ()
        for attempt in range(self._algorithm.measurement_retry_count + 1):
            discarded = self._voltage_provider.prepare_measurement_window()
            if discarded:
                self._emit("stale_samples_discarded", count=discarded)
            collected: list[VoltageSample] = []
            for sample_index in range(sample_count):
                self._cancellation.raise_if_cancelled()
                self._require_workload()
                sample = self._voltage_provider.read_voltage()
                collected.append(sample)
                self._emit(
                    "voltage_updated",
                    core_id=physical_core_id,
                    offset=offset,
                    voltage_v=sample.voltage_v,
                    reference_voltage_v=reference_v,
                    sample_count=sample_index + 1,
                    required_samples=sample_count,
                )
            samples = tuple(collected)
            try:
                statistics = calculate_voltage_statistics(
                    samples,
                    minimum_valid_samples=self._algorithm.minimum_valid_samples,
                    maximum_stddev_v=self._algorithm.maximum_sample_stddev_v,
                )
                break
            except MeasurementUnstableError:
                if attempt >= self._algorithm.measurement_retry_count:
                    raise
                self._wait(self._algorithm.settle_time_seconds)
        if statistics is None:
            raise RuntimeError("measurement retry loop ended without statistics")
        representative = statistics.trimmed_mean_v
        return CandidateMeasurement(
            physical_core_id=physical_core_id,
            offset=offset,
            representative_voltage_v=representative,
            reference_voltage_v=reference_v,
            absolute_error_v=voltage_error(representative, reference_v),
            statistics=statistics,
            captured_at_utc=samples[-1].wall_time_utc,
            samples=samples,
        )

    def _measure_baseline(self, physical_core_id: int) -> CandidateMeasurement:
        """Combine two complete CO=0 windows for one comparable baseline."""
        first = self._measure_candidate(physical_core_id, 0, 0.0)
        second = self._measure_candidate(physical_core_id, 0, 0.0)
        samples = first.samples + second.samples
        statistics = calculate_voltage_statistics(
            samples,
            minimum_valid_samples=self._algorithm.minimum_valid_samples * 2,
            maximum_stddev_v=self._algorithm.maximum_sample_stddev_v,
        )
        representative = statistics.trimmed_mean_v
        return CandidateMeasurement(
            physical_core_id=physical_core_id,
            offset=0,
            representative_voltage_v=representative,
            reference_voltage_v=0.0,
            absolute_error_v=representative,
            statistics=statistics,
            captured_at_utc=samples[-1].wall_time_utc,
            samples=samples,
        )

    def _write_and_verify(self, expected: dict[int, int]) -> None:
        self._cancellation.raise_if_cancelled()
        validated = validate_offsets(expected)
        last_error: Exception | None = None
        for _attempt in range(2):
            try:
                self._backend.set_offsets(validated)
                self._backend.verify_offsets(validated)
                self._emit(
                    "layout_verified",
                    offsets=dict(sorted(validated.items())),
                )
                return
            except BackendError as exc:
                last_error = exc
        raise BackendError("CO write/read-back verification failed after one retry") from last_error

    def _wait(self, seconds: float) -> None:
        self._cancellation.raise_if_cancelled()
        self._require_workload()
        if self._settle_override is not None:
            self._settle_override(seconds)
            self._cancellation.raise_if_cancelled()
            self._require_workload()
            return
        deadline = time.monotonic() + seconds
        while time.monotonic() < deadline:
            self._cancellation.raise_if_cancelled()
            self._require_workload()
            time.sleep(min(0.100, deadline - time.monotonic()))

    def _require_workload(self) -> None:
        if not self._workload.is_running():
            raise BackendError("one or more light-workload workers exited")

    def _transition(self, target: SessionState) -> None:
        self.state_machine.transition(target)
        self._emit("state_changed", state=target.value)

    def _emit(self, event: str, **payload: object) -> None:
        if self._event_callback is not None:
            self._event_callback(event, payload)

    @staticmethod
    def _validate_ranking(
        ranking: list[RankedCore],
        physical_core_ids: tuple[int, ...],
    ) -> list[RankedCore]:
        expected = set(physical_core_ids)
        actual = {core.physical_core_id for core in ranking}
        ranks = [core.rank for core in ranking]
        if (
            len(ranking) != len(expected)
            or actual != expected
            or ranks != list(range(1, len(ranking) + 1))
            or sum(core.is_gold_core for core in ranking) != 1
            or ranking[0].is_gold_core is not True
        ):
            raise ValueError("core ranking is incomplete or inconsistent")
        return ranking

    @staticmethod
    def _select_reference_core(
        ranking: list[RankedCore],
        baselines: dict[int, CandidateMeasurement],
        tolerance_v: float,
    ) -> RankedCore:
        """Choose a meaningfully lower CO=0 baseline, preserving rank within tolerance."""
        reference = ranking[0]
        reference_voltage = baselines[reference.physical_core_id].representative_voltage_v
        for ranked_core in ranking[1:]:
            candidate_voltage = baselines[ranked_core.physical_core_id].representative_voltage_v
            if candidate_voltage < reference_voltage - tolerance_v:
                reference = ranked_core
                reference_voltage = candidate_voltage
        return reference

    @staticmethod
    def _rank_by_measured_voltage(
        ranking: list[RankedCore],
        baselines: dict[int, CandidateMeasurement],
    ) -> list[RankedCore]:
        """Rank lower measured CO=0 baselines first, preserving input order on ties."""
        ordered = sorted(
            ranking,
            key=lambda core: (
                baselines[core.physical_core_id].representative_voltage_v,
                core.rank,
            ),
        )
        return [
            replace(
                core,
                rank=index,
                quality_score=baselines[core.physical_core_id].representative_voltage_v,
                is_gold_core=index == 1,
                is_silver_core=index == 2,
                source="measured-voltage",
            )
            for index, core in enumerate(ordered, start=1)
        ]

    @staticmethod
    def _with_reference(
        measurement: CandidateMeasurement,
        reference_v: float,
    ) -> CandidateMeasurement:
        """Return a baseline/candidate carrying the selected dynamic reference."""
        return CandidateMeasurement(
            physical_core_id=measurement.physical_core_id,
            offset=measurement.offset,
            representative_voltage_v=measurement.representative_voltage_v,
            reference_voltage_v=reference_v,
            absolute_error_v=voltage_error(
                measurement.representative_voltage_v,
                reference_v,
            ),
            statistics=measurement.statistics,
            captured_at_utc=measurement.captured_at_utc,
            samples=measurement.samples,
        )

    @staticmethod
    def _zero_offset_result(
        ranked_core: RankedCore,
        measurement: CandidateMeasurement,
    ) -> CoreAlignmentResult:
        return CoreAlignmentResult(
            physical_core_id=ranked_core.physical_core_id,
            logical_cpu_ids=ranked_core.logical_cpu_ids,
            quality_rank=ranked_core.rank,
            is_gold_core=ranked_core.is_gold_core,
            is_silver_core=ranked_core.is_silver_core,
            calculated_offset=0,
            measured_voltage_v=measurement.representative_voltage_v,
            reference_voltage_v=measurement.reference_voltage_v,
            voltage_delta_v=(
                measurement.representative_voltage_v - measurement.reference_voltage_v
            ),
            matched=True,
            status=MatchStatus.MATCHED,
            measurements=(measurement,),
        )
