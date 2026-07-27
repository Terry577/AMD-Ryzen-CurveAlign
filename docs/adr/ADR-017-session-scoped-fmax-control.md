# ADR-017: Add session-scoped FMax control with saved-value restoration

Status: Accepted

## Context

Arca ryzen-smu-cli v0.3.0 exposes `--get-fmax` and `--set-fmax`. Voltage alignment
results are easier to compare when the maximum-frequency limit used for a run is visible
and intentional. A permanent or silently persisted frequency change would conflict with
CurveAlign's session-scoped safety model.

FMax writes can destabilize a system, particularly when the requested limit is raised.
Like CO cleanup, software restoration cannot run after a hard lock, blue screen, power
loss, or forced process termination.

## Decision

- Startup component detection reads the current FMax. Unsupported FMax does not disable
  the existing CO workflow; the FMax controls remain unavailable for that machine.
- The main window exposes transient minus/plus controls in fixed 25 MHz steps. The
  selected value is initialized from the detected hardware value and is not persisted to
  `settings.json`.
- Immediately before a session, the Worker reads FMax again and records that fresh value
  as the restoration source. The startup reading is display state, not restoration state.
- A target different from the fresh source is written and read back before CO measurement
  starts. A mismatch or command failure aborts measurement.
- Normal completion, cooperative stop, sensor failure, workload failure, CO failure, and
  other catchable errors all attempt to restore and read back the saved FMax.
- FMax restoration is independent of all-core CO=0 restoration. Failure of one cleanup
  path does not prevent attempting the other, and either failure makes the session fail.
- Restoration retries once. The JSON report records original FMax, test FMax, and whether
  the original value was restored.
- Dry Run may simulate the same lifecycle but never calls the SMU executable.
- CurveAlign still does not expose PBO Scalar, core-disable, enable-all, Boost Override,
  or power-limit writes.

## Consequences

Users can compare runs at a visible FMax and can move in exact backend-supported steps.
Every Hardware Mode confirmation must describe a changed FMax and its restoration target.

If FMax is unsupported, startup shows that state and the rest of CurveAlign remains
usable. If a real session changes FMax and the process loses all execution opportunity,
the user must verify or restore FMax with a trusted tool after reboot.

ADR-016 remains current for the pinned backend and CO boundary. Its decision not to expose
FMax is superseded only by this narrowly scoped session feature.
