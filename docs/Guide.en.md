# AMD Ryzen CurveAlign user guide

[Home](../README.en.md) · [简体中文](Guide.md) · [CPU catalog](Compatibility.md) · [Windows test results](Verification.en.md)

> [!WARNING]
> `AMD-Ryzen-CurveAlign.exe` in version 1.0.1 is unsigned. Testing on Ryzen hardware is still pending. Calculating and applying results can both write to the CPU. Use a dedicated test PC, back up your settings and leave **Startup apply** disabled for the first test.

## 1. Download and inspect

**Upgrading from v1.0.0?** The startup task is tied to the full executable path. If enabled, turn off startup apply in the old app, confirm task removal, then exit it. Keep that installation and use a new folder for this release. Local settings and history carry over. Check the CPU, CO and FMax before enabling startup apply again. If the task still points to the old app, resolve it there. Do not edit its path by hand.

1. Download `AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip` and its `.sha256` file from the [release](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1). Running the app requires no Python, SDK or separate source download.
2. Open PowerShell in your download directory. Compare the calculated SHA-256 with both the release page and the checksum file. Stop if any value differs.
3. Install the [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [official PawnIO](https://pawnio.eu/). Verify the installer signatures. The app does not install drivers. If Windows blocks a driver, stop and keep security protections enabled.
4. Close other tuning tools. Extract the entire ZIP to a new directory writable only by administrators. Keep your previous installation. Compare the executable’s SHA-256 with the release page and `AMD-Ryzen-CurveAlign.exe.sha256`. Stop if any value differs. Run `AMD-Ryzen-CurveAlign.exe` as administrator.
5. Choose **Detect**. Check the CPU model, usable cores, CCD layout, sensor and standard FMax. An unknown CPU blocks automatic calculation. If a previous run was interrupted, review recovery first.

```powershell
$zip = "AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip"
(Get-FileHash -Algorithm SHA256 $zip).Hash
Get-Content "$zip.sha256"
```

## 2. Read a measurement

**Std. FMax** comes from the CPU catalog. **Detected** is a snapshot of the most recent successful hardware detection. The compact view shows both values. In the detailed view, hover over standard FMax to see the detected value. They may differ. The app reads the hardware again before a run.

**CO** is the Curve Optimizer offset for a core. **FMax** is the frequency ceiling the app reads or sets. Each group of cores on a dual-CCD CPU has its own reference.

Select a CCD in the detailed view. In the [example on the home page](../README.en.md), core 2 is testing `-12`. Its measured voltage of `1.2184 V` is `6.6 mV` below the `1.2250 V` reference. The row still says **Testing**. This measurement alone cannot establish whether `-12` is stable.

| Control | What it does |
|---|---|
| Core ranking | Validate a complete ranking or let the app rank cores by measured voltage. |
| Sampling profile and CO floor | Set the settling time, sampling window and search range. Check the confirmation screen for the test scope and estimated duration. |
| Built-in all-thread light load | Provides load during measurement. Manage external loads separately. |
| Voltage-limit profiles | Test lower voltage targets after alignment. Between stages you can continue, keep completed profiles or cancel the run. |
| Tuning curves | Opt in on the confirmation screen. Each CCD needs 17 frequencies, four layouts and at least 136 sampling windows. This option is off by default. |

Confirming **Start** permits actual hardware adjustments. To end a run, select **Stop and restore** and wait for readback. Avoid force-quitting the app.

## 3. Check recovery before using a result

The Windows tester separately restored the initial FMax after verifying the standard value at the end of a valid run. The app itself stops at the recovery target listed below.

| Outcome | Recovery target |
|---|---|
| Valid result | Original CO and standard FMax for the CPU model |
| Cancellation, timeout, failure or invalid all-zero result | Original CO and original FMax |
| Hard lock, power loss, forced termination or driver error | Restoration may be incomplete. Detect the environment again and compare actual readings. |

If recovery is uncertain, preserve `recovery.pending` and the logs. Stop further writes and keep **Startup apply** off. Detection checks current readings without replaying the last command.

In **Apply result**, loading, renaming, switching and deleting profiles leave the CPU unchanged. Before confirming a manual write, check every core, FMax, the target hardware and any changes to an existing startup snapshot. Validate stability independently.

## 4. Compare curves and checkups

- **Tuning curves** compare zero CO, aligned CO and aligned CO minus eight from the same complete run. Selecting a point previews it. Combined writes require the default Arca backend.
- **Quality curves** compare complete runs in the same environment. A single run produces one line. Imported purple reference curves are kept separate from local statistics and profiles. Refresh to hide a reference or select it and click × to delete it.
- **Tuning checkup** records trends, Boost and steady state. It displays temperature for analysis and has no automatic temperature cutoff. It keeps up to 20 reports and can start a workload without writing CO or FMax. See the [CPU catalog](Compatibility.md) for temperature reference coverage.

## 5. Export and back up

**Settings → History** lists sessions, steps, raw samples, decisions and recovery readings. A valid session can reconstruct the files below. Reconstructed reports use recorded step times and carry a `reconstructed` marker. Keep the originals.

| File | Contents |
|---|---|
| `result.json` | Structured result |
| `results.csv` | Per-core results |
| `candidates.csv` | Candidate offsets and readings |
| `samples.csv` | Individual samples |
| `voltage_profiles.csv` | Target-voltage profiles |

Local data defaults to `%ProgramData%\CurveAlign\Local`. Deleting a session also deletes its steps and curves. Separate profiles, startup snapshots and original report files remain. Review v2 reports before import. Importing does not activate or apply a profile.

Use **Settings → Backup** to export a ZIP. Keep it private. It includes machine-specific material and may contain hardware identifiers. The archive is not encrypted as a whole. To check a backup from the extracted distribution, run `python restore_backup.py backup.zip` with Python 3.10+. The default operation verifies the archive without replacing live data.

[Migration and rollback (中文)](Migration.md) · [Local Legacy setup](Development.md#legacy) · [Security reporting](SECURITY.md)
