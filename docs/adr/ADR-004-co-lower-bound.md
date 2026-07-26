# ADR-004: Hard CO lower bound is -50; search floor is configurable

Status: Superseded by ADR-012

CurveAlign accepts only signed integers from `0` to `-50`, inclusive. Validation rejects
values outside this hard safety envelope. The product search floor is configurable from
`-1` through `-50` and defaults to `-30`; it must always be negative. The same selected
floor is used for the reference layout, non-target cores, and the candidate sequence.
It never clamps. Search uses a fixed `-1` step.
