# Windows verification

[简体中文](Verification.md) · [Run log (中文)](Windows-checklist.md) · [Release checklist](Release.md)

**The [hardware tests](Windows-checklist.md) cover only part of the earlier v1.0.0-local.4 preview.** The physical tests used one single-CCD Ryzen system running Windows 11 x64 with Arca and PawnIO. The local.5 preview has only been tested with automated checks. Neither the screenshots nor the simulated devices establish hardware stability.

## What ran on the test PC

| Path | Evidence | Limits |
|---|---|---|
| Detection and sensors | With the InpOut service and files absent, the revised package started, detected the processor and read CO, FMax and sensor data. Independent reads agreed with the baseline. | The older local.3 preview could install InpOut during detection. The new app leaves existing drivers alone. |
| Tuning checkup | Run CA12 completed the per-core probes, four warm-up stages and a sustained load. The checkup reached steady state after 200 seconds. It recorded 560 of 560 samples and 419 of 420 heartbeats. CO and FMax remained unchanged. | Earlier attempts stopped or failed qualification. Temperature informs the report. The app has no automatic temperature cutoff. |
| Alignment and voltage-limit search | Run UA01 completed measured ranking, alignment, one lower target and a sweep of 136 windows at 68 checkpoints. UA03 used a manual ranking without a sweep. Both exported reports. | Tests used a custom floor. These offsets are specific to the test PC. |
| Recovery | A controlled combined write and both alignment runs were checked with new reads. A successful calculation restored the initial CO and the **catalog FMax**. The tester then separately restored the initial FMax. | The catalog value may differ from the initial reading. Recovery after power loss or a hard lock is unverified. |
| Network isolation | The recorded process trees showed no attributable DNS or network events during the covered runs. Application firewall isolation also allowed startup and detection. | A physically disconnected cold start and full coverage of all application paths remain open. |

The [detailed log](Windows-checklist.md) identifies each run and records failed attempts. Raw traces and machine-specific measurements stay on the test PC.

## Version 1.0.1

The tuning algorithm is unchanged from 1.0.0. Isolated checks cover startup task XML and snapshot paths without registering a task. `python scripts/check_windows_ui.py --packaged` verifies the Windows ZIP and runs `AMD-Ryzen-CurveAlign.exe` with sample data in both languages. The release is unsigned and still needs Ryzen hardware testing.

## Version 1.0.0

Version 1.0.0 keeps the hardware logic from local.5 and updates version information and packaging. The Windows tests use simulated devices and sample views. The 1.0.0 executable is unsigned. Verification tests use a signed Windows SDK tool and check that signature verification rejects the unsigned CurveAlign executable. Physical validation of this version is pending.

## Automated checks for v1.0.0-local.5

The hosted Windows job builds both configurations, runs the Arca tests, exercises the recovery paths against in-memory devices and a temporary SQLite database, renders 27 WPF views per language and verifies the Windows archive and corresponding source.

- A changed CO or FMax between confirmation and execution must prevent the write. A failed boot snapshot update must undo the linked last-applied snapshot.
- Recheck offsets after changing FMax. A workload stop failure must keep the recovery gate closed without repeating an already verified write to the same target.
- Simulated faults exercise cancellation, timeouts, missing samples, readback drift and failed recovery. The tests never register startup tasks or write to the physical CPU.

## Hardware coverage still needed

Follow the [user guide](Guide.en.md) to verify the version you downloaded and back up the previous installation. Leave startup apply disabled. Check topology, sensors, initial CO and FMax, and catalog FMax before testing. Stop if readings look wrong. For controlled runs, record readbacks after cancellation and successful completion separately from the local.4 results.

Outstanding paths include dual CCDs, the optional Legacy backend, manual profile application and linked startup snapshots, login and reboot, cold startup without a physical network link, real multi-monitor scaling and migration of existing user data. Leave untested paths marked as such.
