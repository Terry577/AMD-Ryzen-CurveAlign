# ADR-012: Extend the hard CO lower bound and expose conservative presets

Status: Superseded by ADR-016

## Context

ADR-004 limited every CO value to `-50..0`. The product now needs explicit low, medium,
and high search presets at `-30`, `-50`, and `-70`, plus an advanced custom value. A
`-50` hard boundary cannot represent the requested high preset.

No negative CO value can be described as universally safe. A deeper search may freeze or
restart the machine before CurveAlign can restore the zero layout.

## Decision

- The validation envelope is `-100..0`, inclusive. Values outside it are rejected and are
  never clamped.
- The product exposes low `-30`, medium `-50`, and high `-70` search-floor presets. Low is
  the default.
- Custom search floors use a warning dialog and accept `-100..-1`.
- Search continues to use a fixed `-1` step.
- Every candidate remains a complete per-core layout, followed by full readback
  verification before sampling.
- Normal completion, cancellation, and handled errors still converge on the all-core
  `CO=0` recovery path.

## Consequences

The high preset and custom values below `-50` materially increase instability risk. The
UI and documentation must state that presets are convenience levels rather than safety
certification. Automated tests may verify validation and layout behavior with these
values, but must not explore them on real hardware.

ADR-004 is superseded only for its numeric boundary. Its signed-value, no-clamping,
configurable-floor, and fixed-step decisions remain in force.
