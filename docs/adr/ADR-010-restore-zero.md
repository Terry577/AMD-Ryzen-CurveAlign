# ADR-010: Every handled exit restores zero

Status: Superseded by the v0.6.2 exact pre-run CO restoration policy.

Current behavior snapshots the complete per-core hardware layout in the `-50..+50`
observation range before the first write and restores that exact layout on every handled
exit. Product search remains negative-only. The historical decision below describes the
older through-v0.6.1 neutral-zero cleanup policy.

Normal completion, cooperative cancellation, and handled failures stop the workload and
write/read-back verify CO `0` on every core. This decision covers exits while the process
still has an opportunity to execute its cleanup path. v0.3.0 does not persist a recovery
record, restore the startup layout, or recover a previously interrupted process; power
loss, blue screen, hard lock and forced termination remain outside the guarantee.
