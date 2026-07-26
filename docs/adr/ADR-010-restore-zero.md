# ADR-010: Every handled exit restores zero

Status: Accepted

Normal completion, cooperative cancellation, and handled failures stop the workload and
write/read-back verify CO `0` on every core. This decision covers exits while the process
still has an opportunity to execute its cleanup path. v0.2.6 does not persist a recovery
record, restore the startup layout, or recover a previously interrupted process; power
loss, blue screen, hard lock and forced termination remain outside the guarantee.
