# Cloud release history

Technical changes by historical tag. Hardware, packaging and compatibility notes apply to the version shown. See the [current project](https://github.com/Terry577/CurveAlign) for current instructions.

## v0.8.0 - 2026-08-12

- Added tuning checkup profiles, idempotent reports and environment isolation for live layouts with disabled cores or CCDs.
- Rejected incomplete reports. Preserved steady-state evidence and accepted conservative conclusions consistent with that evidence.

## v0.7.5 - 2026-08-11

- Returned zero-offset, aligned and aligned-minus-eight tuning data from a single run. Each set includes the per-core layout and 17 voltage points.
- Checked device and calculation provenance while retaining existing silicon comparisons.

## v0.7.4 - 2026-08-10

- Derived evidence deadlines from the sampling plan for both local sessions and node callbacks.
- Expired sessions become terminal without creating results, profiles or comparison samples. Added deadline coverage.

## v0.7.3 - 2026-08-10

- Derived best, worst and current-device curves from complete zero-offset baselines for the same model. Excluded manual clocks, incomplete samples and simulated sessions.
- Preserved node checkpoint provenance without exposing installation identifiers in comparisons.

## v0.7.2 - 2026-08-09

- Added protocol 2.1, structured invalid-FMax results, direct and relayed scheduling, and durable callback acknowledgements.
- Extended PostgreSQL migrations and integration tests. Fixed expired assignment recovery, timestamp normalization and sample attribution.
