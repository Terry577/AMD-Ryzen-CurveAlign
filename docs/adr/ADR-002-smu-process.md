# ADR-002: SMU control is an independent process

Status: Accepted

CurveAlign invokes unmodified `ryzen-smu-cli` with absolute-path, timeout-bound,
`shell=False` subprocess calls. Its GPL-3.0 source is not copied or linked into CurveAlign.
