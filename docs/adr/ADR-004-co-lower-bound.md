# ADR-004: CO lower bound is -50

Status: Accepted

Version 0.1 accepts only signed integers from `0` to `-50`, inclusive. Validation rejects;
it never clamps. Search uses a fixed `-1` step.
