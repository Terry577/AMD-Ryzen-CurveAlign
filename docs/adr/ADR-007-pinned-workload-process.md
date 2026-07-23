# ADR-007: Pinned workload uses a process

Status: Accepted

The real light-load implementation will use a dedicated, affinity-pinned process with a
configurable duty cycle, avoiding GUI and GIL interference.
