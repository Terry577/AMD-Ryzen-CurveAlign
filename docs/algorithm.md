# Voltage-alignment algorithm

CurveAlign 0.1 ranks physical cores best to worst. Rank 1 is Gold, rank 2 is Silver.
With a pinned 5% light workload, Gold remains at CO `0` and every other core is temporarily
set to the user-selected negative search floor; the median stable Gold voltage is `Vref`.

For every remaining physical core:

1. Set that core to `0` and every other core to the selected negative floor.
2. Test every signed candidate `0, -1, …, selected floor`.
3. After settling, collect a timestamped sample window.
4. Reject a window whose population standard deviation exceeds 6 mV; retry up to three
   times.
5. Compare its median with `Vref` using the configured ±3 mV tolerance.
6. Stop on a tolerance match, a crossing, cancellation/failure, or the selected floor.
7. On a crossing, select the smaller absolute voltage error. On an exact tie, select the
   value closer to zero.
8. If the selected floor remains above `Vref + tolerance`, return `LIMIT_REACHED`,
   `matched=false`.

Gold always returns `0`. Every handled exit stops the workload and attempts to write and
verify zero on every core. Final suggestions are exported but not applied.

The deterministic mock uses:

```text
V(core, offset) = 1.225 V + 0.004 V × (offset - target_offset) + bounded noise
```

This model verifies orchestration and selection rules. It is not a CPU electrical model.
