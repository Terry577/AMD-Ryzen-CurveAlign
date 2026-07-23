# ADR-003: Algorithm and hardware are decoupled

Status: Accepted

Typed protocols isolate CO, voltage, workload, ranking, and topology behavior. The complete
algorithm must run against mocks without importing concrete hardware code.
