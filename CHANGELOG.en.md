# Compute Node release history

Technical changes by historical tag. Hardware, packaging and compatibility notes apply to the version shown. See the [current project](https://github.com/Terry577/CurveAlign) for current instructions.

## v0.1.2 - 2026-08-10

- Added checkpoints tying completed samples to the assigned session, device and result.
- Kept completion messages compact by carrying checkpoints in node callbacks. Preserved protocol 2.0 compatibility.

## v0.1.0 - 2026-08-08

- Introduced a separate compute node with short-lived assignments, persistent state and callback acknowledgements.
- Isolated same-host ingress and internal services. Improved topology assertions and compatibility with earlier terminal messages.
