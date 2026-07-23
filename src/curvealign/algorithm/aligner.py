"""Hardware-independent per-core voltage alignment engine."""

import math
import time
from collections.abc import Callable
from datetime import UTC, datetime
from uuid import uuid4

from curvealign.algorithm.limits import candidate_offsets, validate_offsets
from curvealign.algorithm.matching import (
    crossed_reference,
    is_voltage_match,
    select_nearest_candidate,
    voltage_error,
)
from curvealign.algorithm.sampling import calculate_voltage_statistics
from curvealign.application.cancellation import CancellationToken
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
    VoltageSample,
)
from curvealign.domain.protocols import (
    CoreRankingProvider,
    CurveOptimizerBackend,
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
    ) -> None:
        self._backend = backend
        self._voltage_provider = voltage_provider
        self._workload = workload
        self._ranking_provider = ranking_provider
        self._cpu_info = cpu_info
        self._algorithm = algorithm or AlgorithmSettings()
        self._sampling = sampling or SamplingSettings()
        self._cancellation = cancellation or CancellationToken()
        self._settle = settle or time.sleep
        self.state_machine = SessionStateMachine()

    def run(self, sensor_id: str) -> AlignmentSessionResult:
        """Execute one complete session and restore every core to zero before returning."""
        started = datetime.now(UTC)
        session_id = str(uuid4())
        results: list[CoreAlignmentResult] = []
        failed = False
        cancelled = False
        provider_initialized = False

        self.state_machine.transition(SessionState.PREFLIGHT)
        try:
            topology = self._backend.get_enabled_core_mapping()
            self.state_machine.transition(SessionState.SAVING_INITIAL_STATE)
            initial_offsets = validate_offsets(self._backend.get_offsets())
            if set(initial_offsets) != set(topology.physical_core_ids):
                raise BackendError("backend did not return every physical core offset")

            self.state_machine.transition(SessionState.RESETTING_TO_ZERO)
            self._write_and_verify(dict.fromkeys(topology.physical_core_ids, 0))

            self.state_machine.transition(SessionState.STARTING_SENSOR)
            self._voltage_provider.initialize()
            provider_initialized = True
            self._voltage_provider.select_sensor(sensor_id)
            self.state_machine.transition(SessionState.CALIBRATING_SENSOR)

            ranking = self._validate_ranking(
                self._ranking_provider.get_ranked_physical_cores(),
                topology.physical_core_ids,
            )
            self.state_machine.transition(SessionState.RANKING_CORES)

            gold = ranking[0]
            self.state_machine.transition(SessionState.STARTING_WORKLOAD)
            self._workload.start(gold.logical_cpu_ids[0])
            reference_layout = dict.fromkeys(topology.physical_core_ids, -50)
            reference_layout[gold.physical_core_id] = 0
            self._write_and_verify(reference_layout)
            self.state_machine.transition(SessionState.MEASURING_REFERENCE)
            reference_measurement = self._measure_candidate(gold.physical_core_id, 0, 0.0)
            reference_v = reference_measurement.representative_voltage_v
            reference_measurement = CandidateMeasurement(
                physical_core_id=reference_measurement.physical_core_id,
                offset=0,
                representative_voltage_v=reference_v,
                reference_voltage_v=reference_v,
                absolute_error_v=0.0,
                statistics=reference_measurement.statistics,
                captured_at_utc=reference_measurement.captured_at_utc,
                samples=reference_measurement.samples,
            )
            self.state_machine.transition(SessionState.SAVING_RESULT)
            results.append(self._gold_result(gold, reference_measurement))

            for ranked_core in ranking[1:]:
                self._cancellation.raise_if_cancelled()
                self.state_machine.transition(SessionState.STARTING_WORKLOAD)
                self._workload.start(ranked_core.logical_cpu_ids[0])
                baseline = dict.fromkeys(topology.physical_core_ids, -50)
                baseline[ranked_core.physical_core_id] = 0
                self._write_and_verify(baseline)
                self.state_machine.transition(SessionState.TESTING_CORE)
                results.append(self._align_core(ranked_core, baseline, reference_v))
                self.state_machine.transition(SessionState.SAVING_RESULT)

        except CancellationRequested:
            cancelled = True
            raise
        except Exception:
            failed = True
            raise
        finally:
            self._workload.stop()
            if self.state_machine.state not in {
                SessionState.RESTORING_ZERO,
                SessionState.COMPLETED,
                SessionState.CANCELLED,
                SessionState.FAILED,
            }:
                self.state_machine.transition(SessionState.RESTORING_ZERO)
            restore_error: Exception | None = None
            try:
                topology = self._backend.get_enabled_core_mapping()
                self._write_and_verify(dict.fromkeys(topology.physical_core_ids, 0))
            except Exception as exc:
                restore_error = exc
                failed = True
            if provider_initialized:
                self._voltage_provider.close()
            if restore_error is not None:
                self.state_machine.transition(SessionState.FAILED)
                raise BackendError("failed to restore every core to CO=0") from restore_error
            if cancelled:
                self.state_machine.transition(SessionState.CANCELLED)
            elif failed:
                self.state_machine.transition(SessionState.FAILED)

        self.state_machine.transition(SessionState.EXPORTING)
        completed = datetime.now(UTC)
        self.state_machine.transition(SessionState.COMPLETED)
        status = "cancelled" if cancelled else "failed" if failed else "completed"
        return AlignmentSessionResult(
            session_id=session_id,
            cpu=self._cpu_info,
            started_at_utc=started,
            completed_at_utc=completed,
            reference_core_id=ranking[0].physical_core_id,
            reference_voltage_v=reference_v,
            results=tuple(results),
            status=status,
        )

    def _align_core(
        self,
        ranked_core: RankedCore,
        baseline: dict[int, int],
        reference_v: float,
    ) -> CoreAlignmentResult:
        measurements: list[CandidateMeasurement] = []
        selected: CandidateMeasurement | None = None
        status = MatchStatus.FAILED

        for offset in candidate_offsets():
            self._cancellation.raise_if_cancelled()
            self.state_machine.transition(SessionState.APPLYING_CANDIDATE)
            candidate_layout = dict(baseline)
            candidate_layout[ranked_core.physical_core_id] = offset
            self._write_and_verify(candidate_layout)
            self.state_machine.transition(SessionState.SETTLING)
            self._settle(self._algorithm.settle_time_seconds)
            self.state_machine.transition(SessionState.SAMPLING)
            measurement = self._measure_candidate(
                ranked_core.physical_core_id,
                offset,
                reference_v,
            )
            measurements.append(measurement)
            self.state_machine.transition(SessionState.EVALUATING)

            if is_voltage_match(
                measurement.representative_voltage_v,
                reference_v,
                self._algorithm.voltage_tolerance_v,
            ):
                selected = measurement
                status = MatchStatus.MATCHED
                break
            if len(measurements) >= 2 and crossed_reference(measurements[-2], measurement):
                selected = select_nearest_candidate(measurements[-2:])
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
                    selected = select_nearest_candidate(measurements)
                    status = MatchStatus.NEAREST_MATCH
                break

        if selected is None:
            raise RuntimeError("alignment search exhausted without a selected candidate")
        matched = status is MatchStatus.MATCHED
        return CoreAlignmentResult(
            physical_core_id=ranked_core.physical_core_id,
            logical_cpu_ids=ranked_core.logical_cpu_ids,
            quality_rank=ranked_core.rank,
            is_gold_core=False,
            is_silver_core=ranked_core.is_silver_core,
            calculated_offset=selected.offset,
            measured_voltage_v=selected.representative_voltage_v,
            reference_voltage_v=reference_v,
            voltage_delta_v=selected.representative_voltage_v - reference_v,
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
            samples = tuple(self._voltage_provider.read_voltage() for _ in range(sample_count))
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
                self._settle(self._algorithm.settle_time_seconds)
        if statistics is None:
            raise RuntimeError("measurement retry loop ended without statistics")
        representative = statistics.median_v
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

    def _write_and_verify(self, expected: dict[int, int]) -> None:
        validated = validate_offsets(expected)
        last_error: Exception | None = None
        for _attempt in range(2):
            try:
                self._backend.set_offsets(validated)
                self._backend.verify_offsets(validated)
                return
            except BackendError as exc:
                last_error = exc
        raise BackendError("CO write/read-back verification failed after one retry") from last_error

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
    def _gold_result(
        gold: RankedCore,
        measurement: CandidateMeasurement,
    ) -> CoreAlignmentResult:
        return CoreAlignmentResult(
            physical_core_id=gold.physical_core_id,
            logical_cpu_ids=gold.logical_cpu_ids,
            quality_rank=gold.rank,
            is_gold_core=True,
            is_silver_core=False,
            calculated_offset=0,
            measured_voltage_v=measurement.representative_voltage_v,
            reference_voltage_v=measurement.reference_voltage_v,
            voltage_delta_v=0.0,
            matched=True,
            status=MatchStatus.MATCHED,
            measurements=(measurement,),
        )
