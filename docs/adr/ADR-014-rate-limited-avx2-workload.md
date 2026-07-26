# ADR-014: Rate-limit the all-thread AVX2 workload

Status: Superseded by ADR-015

## Context

v0.1.15 kept one pinned worker on every logical processor, but each worker continuously
scanned its entire memory slice with AVX2 loads and stores. A short CO=0 smoke test proved
process mechanics, not electrical safety under negative Curve Optimizer values. Real
hardware use showed that the implementation was substantially stronger than the intended
light workload and could immediately destabilize the system.

## Decision

- Keep one affinity-pinned worker per supplied Windows group processor.
- Keep AVX2 as the only SIMD path and retain one process-wide, configurable memory
  allocation.
- Limit each steady-state burst to two 256-bit load/XOR/store operations (one 64-byte
  cache line).
- Execute 32,768 `PAUSE` instructions after every burst. Workers remain scheduled and
  continuously participate without continuously issuing memory traffic.
- Insert a smaller `PAUSE` interval while pre-touching pages to reduce startup pressure.
- Report `load_profile=rate_limited`, burst size, and pause count in the `ready` message.
  The Python controller must reject a helper that does not report this profile.
- Validate helper mechanics only at CO=0. Automated validation must not infer that a
  negative CO is safe.

## Consequences

Task Manager can show all logical processors active while actual AVX2 memory traffic is
far below the v0.1.15 continuous scan. The fixed conservative profile is intentionally
not user-adjustable in v0.1.16; the visible memory percentage controls allocation size,
not instruction pressure.

`PAUSE` timing and voltage behavior vary by CPU, BIOS, scheduler, and power plan. This
implementation therefore does not claim equivalence with AIDA64 or any stability test.
Users can still disable the built-in helper and supply an external load.

ADR-013 is superseded for the steady-state loop and readiness contract. It remains the
historical record of the withdrawn v0.1.15 implementation.

ADR-015 supersedes the exact scheduler priority, pause count, and readiness identity
after v0.1.17 showed that normal-priority pause loops could starve Sensor Helper.
