# ADR-013: Use a dedicated AVX2 memory workload helper

Status: Superseded by ADR-014

## Context

The original product workload interpreted 5% as per-thread CPU duty cycle: each Python
worker ran for roughly 5 ms and slept for 95 ms. The intended reference workload uses
5% as process-wide physical-memory allocation while every logical processor stays active.
Python scalar arithmetic also cannot provide a controlled SIMD and memory-access profile.

## Decision

- The built-in Hardware Mode workload runs in a dedicated .NET 8 x64 helper process.
- AVX2 is required and is the only SIMD implementation. There is no AVX-512 code path.
- The helper allocates one process-wide unmanaged buffer equal to a configurable
  `1%..25%` of total physical memory; the default is 5%.
- The buffer is divided into non-overlapping vector-aligned slices. One thread is created
  for every supplied Windows group processor and pinned with `SetThreadGroupAffinity`.
- Workers pre-touch their pages, synchronize startup, then continuously perform AVX2
  load/XOR/store passes without duty-cycle sleeps.
- The helper emits JSON Lines `ready`, `heartbeat`, `error`, and `stopped` messages.
  CurveAlign does not begin voltage measurement until `ready` confirms AVX2 and the full
  worker count.
- Missing workers, process exit, malformed protocol data, or heartbeat timeout fail the
  workload port. The alignment engine then follows its existing stop and CO=0 recovery
  path.
- Legacy `per_logical_load_percent` values migrate to the new default 5% rather than being
  reused with a different and potentially dangerous meaning.

## Consequences

Task Manager utilization can remain high while package power is lower than a dense
floating-point renderer because the loop is memory-bound. This does not make it harmless:
CPU, memory-controller, and DRAM temperatures can rise.

The helper approximates an observable AVX2 system-memory workload. It does not claim
instruction-level equivalence with AIDA64 or stability certification.

ADR-007 is superseded because the product no longer uses a configurable duty-cycle
process. Historical Phase 0 duty-cycle probes remain diagnostic artifacts and are not the
v0.1.15 product workload. v0.1.15 was later withdrawn after real negative-CO use showed
that continuous full-buffer scanning was too strong; ADR-014 defines the replacement.
