# Voltage-alignment algorithm

CurveAlign ranks physical cores best to worst. Rank 1 remains labelled Gold and rank 2
Silver, but ranking determines scan order rather than forcing Gold to be the voltage
reference. By default, one persistent, staggered light-load worker runs on every logical
processor throughout the measurement session. Hardware Mode can instead use an external,
user-managed workload; this changes only load ownership, not the CO layouts, sampling,
reference selection, search, or restoration algorithm.

## Pass 1: select a measured reference

For every physical core in ranking order:

1. Set the current core to CO `0` and every other core to the user-selected negative
   search floor.
2. Wait for settling and collect two complete timestamped voltage windows.
3. Combine both windows, remove the lowest and highest 10% of samples, and use the mean
   of the central 80% as that core's comparable CO=0 baseline.

Gold is the initial reference candidate. A later core replaces it only when that core's
baseline is lower by more than the configured voltage tolerance. Differences inside the
tolerance preserve the earlier ranking and prevent reference flapping. The selected core
is marked `参考` in the UI. Its two combined baseline windows—about six seconds with
default settings—become the single locked `Vref` for the rest of the run.

When **measured-voltage ranking** is enabled, Pass 1 instead sorts every core by its
measured CO=0 baseline from low to high. Exact ties preserve the user's input order. The
sorted cores receive new Gold, Silver, and ordinary labels, and the lowest-voltage core
becomes the locked reference.

## Pass 2: align every other core

For every non-reference physical core:

1. Reuse the single `Vref` locked from Pass 1 for every target core and every candidate.
   The reference is not remeasured during Pass 2.
2. Set the target core to the candidate and every other core—including the reference
   core—to the selected negative floor, then verify the full layout.
3. Test every signed candidate `0, -1, …, selected floor`.
4. After settling, discard sensor readings queued before the current layout became
   stable, then collect a timestamped sample window.
5. Reject a window whose population standard deviation exceeds 6 mV; retry up to three
   times.
6. Remove the lowest and highest 10% of samples. Compare the central 80% mean with the
   run-wide locked `Vref` using the configured tolerance. This estimator smooths
   quantized sensor steps while excluding short spikes better than a raw mean.
7. Stop on a tolerance match, a crossing, cancellation/failure, or the selected floor.
8. On a crossing, select the smaller absolute voltage error. On an exact tie, select the
   value closer to zero.
9. If a fresh CO=0 measurement is already below the locked `Vref` beyond
   tolerance, report `MEASUREMENT_UNSTABLE` at `0` rather than silently treating the
   core as aligned or applying a negative value that would move it farther away.
10. If the selected floor remains above `Vref + tolerance`, return `LIMIT_REACHED`,
    `matched=false`.

With measured-voltage ranking enabled, the first non-reference core starts at `0`.
Every later core starts at the preceding measured rank's selected result CO. If that
inherited start is already below `Vref` beyond tolerance, CurveAlign rejects the shortcut
and safely restarts that core from `0`; it never continues farther negative from a known
overshoot.

## Optional target-voltage profiles

When voltage-limit profiling is enabled, CurveAlign first applies the complete set of
Pass 2 result COs simultaneously. It settles and collects a new double-window
measurement on the reference core. This post-apply measurement is the default profile's
reference; the earlier Pass 1 `Vref` is not reused for this purpose.

The first target is the next strictly lower value on a 50 mV grid. Thus `1.2216V` maps
to `1.20V`, `1.2800V` maps to `1.25V`, `1.1700V` maps to `1.15V`, and an exact
`1.2000V` maps to `1.15V`.

For each target, cores are processed in current quality-rank order. A core starts at one
CO step below its result in the preceding profile. Each later ranked core instead starts
at the preceding rank's result in the current target profile. If that inherited
candidate is already below the target beyond tolerance, CurveAlign rejects the shortcut
and restarts at the current core's own preceding-profile CO. The target voltage is
installed as the reference for every core. During each candidate, the current core
receives that candidate and every other core—including cores already completed in this
target profile—stays at the user-selected CO floor. Every candidate is therefore the
same staggered, complete, verified layout used by normal alignment. Search stops at a
tolerance match, voltage crossing, or the user-selected CO floor and chooses the nearest
adjacent result on crossing.

After the complete target profile is recorded, the UI asks whether to continue another
20 mV lower, with **No** as the default. The first target still uses the strictly lower
50 mV grid, so `1.2302V → 1.20V`; later targets use `1.20V → 1.18V → 1.16V`.
The first target is automatic once the option has been confirmed at session start; every
later target requires a new confirmation.

Every handled exit stops the workload and attempts to write and verify zero on every
core. Every successfully verified complete CO layout is written to the session log.
Final suggestions are exported but not applied.

The deterministic mock uses:

```text
V(core, offset) = 1.225 V + 0.004 V × (offset - target_offset) + bounded noise
```

This model verifies orchestration and selection rules. It is not a CPU electrical model.
