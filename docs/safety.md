# Safety model

CurveAlign modifies a firmware-facing runtime setting and cannot promise recovery after a
hard lock, power loss, or reboot. Users must save work before a hardware session.

Hard code constraints:

- hard validation permits only signed CO values `0` through `-50`;
- the product search floor is user-selected from `-1` through `-50` and defaults to `-30`;
- no value clipping;
- no Boost Clock Override write path;
- write/read-back verification and one retry;
- cooperative cancellation that cannot bypass cleanup;
- workload stop followed by all-core CO `0` restoration;
- a recovery marker that remains active until restoration is verified;
- real write tests skipped unless `CURVEALIGN_ALLOW_HARDWARE_WRITE=1`.

Release preflight must additionally verify administrator elevation, Windows 10/11 x64,
AMD identity/support mode, one application instance, complete physical/SMT mapping, SMU
CLI availability/readback, selected voltage/temperature sensors, sensor cadence, reasonable
voltage, temperature below 90°C, and no pending recovery.

The first-round SMU probe has a hard read-only option allowlist. It cannot invoke
`--offset`, PBO Scalar, core-disable, or enable-all commands.

CurveAlign reports a fixed-light-load voltage-alignment suggestion. It is not a complete
stability certification and must never be described as “100% stable” or “absolutely safe.”
