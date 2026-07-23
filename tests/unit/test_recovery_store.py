from curvealign.infrastructure.persistence.recovery_store import RecoveryRecord, RecoveryStore


def test_recovery_record_round_trip_and_clear(tmp_path) -> None:
    store = RecoveryStore(tmp_path / "data" / "recovery.json")
    record = RecoveryRecord(
        session_id="session-1",
        cpu_model="Mock Ryzen",
        initial_offsets={0: -5, 1: 0},
        state="sampling",
        current_core=1,
        current_candidate_offset=-7,
        needs_recovery=True,
        started_at_utc="2026-01-01T00:00:00+00:00",
        updated_at_utc="2026-01-01T00:01:00+00:00",
    )
    store.save(record)
    assert store.load() == record
    restored = store.mark_restored(record)
    assert restored.needs_recovery is False
    assert store.load() == restored
