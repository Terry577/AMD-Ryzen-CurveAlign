# Architecture

CurveAlign uses ports and adapters so hardware-independent code never imports PySide6,
`subprocess`, LibreHardwareMonitor, or a concrete workload implementation.

```text
tools / future PySide6 UI
           |
     application state
           |
   alignment algorithm ---- domain models/protocols
      |        |       |
   CO port  sensor port  workload/ranking ports
      |        |       |
 infrastructure adapters (real probes or deterministic mocks)
```

The signed CO range is validated at the algorithm boundary and again by every backend.
There is no clipping. The hard bounds are `0` and `-50`; the runtime search floor must be
a user-selected negative integer inside those bounds, and `-1` is the only search step.
Boost Clock Override is a constant `0` and has no write port in version 0.1.

The current deliverable deliberately exposes only a read-only SMU adapter. Real write
support is deferred until the read/write/topology behavior is validated on the target
machine with an explicit hardware-test gate.

The sensor helper is a separate .NET process. It emits JSON Lines and can crash without
loading a CLR into the Python process. The helper does not select a sensor based on a
display name; selection requires an enumerated stable identifier and manual validation.

The future GUI will dispatch `AlignmentEngine` to a worker and use Qt signals for updates.
No UI code will call the SMU executable directly.
