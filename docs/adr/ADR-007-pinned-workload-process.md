# ADR-007: Pinned workload uses a process

Status: Superseded by ADR-013

The real light-load implementation uses a dedicated, affinity-pinned process with a
configurable duty cycle, avoiding GUI and GIL interference.
