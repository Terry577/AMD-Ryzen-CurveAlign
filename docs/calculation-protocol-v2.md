# calculation-protocol-v2 · 开发资料节选 / Technical excerpts

## Evidence timeout terminal

Protocol v2 makes the cloud service the only owner of CurveAlign's calculation
policy. The Windows client is an allow-listed hardware executor: it can apply a
complete CO/FMax layout, collect one voltage window, ask the user a bounded
question, restore hardware, and display the signed result. It cannot choose the
next candidate or calculate an alignment locally.

## Calculation actions

The server issues exactly one of four actions at a time:

1. `measure_voltage_window`: complete per-core CO layout, optional FMax, one
   physical/logical target, settle duration, sample interval/count, and whether
   the built-in light workload is required.
2. `await_user_decision`: a fixed prompt code and the two server-selected target
   voltages. The client can only answer continue or stop.
3. `complete`: final report plus the configuration created transactionally for
   this device and the successful FMax restore target.
4. `abort`: reason plus safe restoration instructions.

There is one network round trip per complete voltage window, never one request
per sample. Samples are integer microvolts with monotonic nanosecond timestamps.
The server recomputes all statistics and ignores client-supplied averages.

## Hardware execution

Before the first server action the client captures the exact live CO layout and
FMax. For every measurement action it validates the complete layout and timing
against hard transport limits, writes and reads back CO/FMax, starts only the
bundled allow-listed workload, captures raw samples, stops the workload, reads
back the resulting hardware state, and submits evidence.
