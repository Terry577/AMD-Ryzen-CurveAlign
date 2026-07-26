# ADR-015: Run the continuous workload below normal priority

Status: Accepted

## Context

The v0.1.17 helper reduced AVX2 memory traffic, but every affinity-pinned worker remained
runnable at normal priority while executing `PAUSE`. Windows therefore accounted close
to full CPU time and could delay the normal-priority Sensor Helper for more than one
second. Increasing the pause count alone would reduce memory traffic but would not fix
scheduler starvation.

The intended behavior remains continuous participation on every logical processor, not
a periodic sleep-based duty cycle.

## Decision

- Keep every worker continuously runnable; do not add a periodic sleep to steady state.
- Set both the helper process and every worker thread to `BelowNormal`.
- Keep each AVX2 burst at one 64-byte cache line.
- Use 262,144 `PAUSE` instructions and call `Thread.Yield()` after
  every burst.
- Fix product memory allocation at 5%. The helper's diagnostic CLI remains parameterized,
  but the desktop product exposes no allocation control.
- Report `load_profile=continuous_ultralight`, `scheduler_priority=below_normal`, and
  the exact burst parameters. The Python controller rejects earlier helper profiles.
- Increase the Sensor Helper queue wait from one to three seconds. Process exit and
  malformed data still fail immediately.
- Add a Windows joint smoke test that runs the real Sensor Helper stream while all
  workload workers are active.

## Consequences

With no competing normal-priority work, Task Manager can still show all logical
processors continuously occupied. Sensor Helper and UI work can preempt the synthetic
load instead of waiting behind it.

This profile is intentionally extremely light in useful AVX2 work. It is neither an
AIDA64 implementation nor a stability test, and a negative CO can still freeze or reboot
the machine.
