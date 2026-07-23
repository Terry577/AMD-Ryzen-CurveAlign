# ADR-010: Every handled exit restores zero

Status: Accepted

Normal completion, cooperative cancellation, and handled failures stop the workload and
write/read-back verify CO `0` on every core. Recovery state covers interrupted processes,
but no software can guarantee recovery after power loss or a hard lock.
