# ARCA release history

Technical changes by historical tag. Hardware, packaging and compatibility notes apply to the version shown. See the [current project](https://github.com/Terry577/CurveAlign) for current instructions.

## v0.8.0 - 2026-08-12

- Added a read-only tuning checkup using Arca 0.5.0 telemetry. The four stages produce live readings, three conclusions and up to 20 local reports.
- Serialized hardware activity across calculations, profile application, curves and checkups. Improved process cleanup on lost streams, resume, view changes and exit.

## v0.7.3 - 2026-08-11

- Added silicon comparisons and three tuning curves from the same run. Selecting a point only previews a preset. Applying CO and FMax together requires confirmation and attempts recovery of both on failure.
- Improved dual-CCD editing, overlapping point selection and load exclusion. Added warm-up, a steady-state timer, Vcore and temperature readings.
- Removed simulated runs. Main calculations use model reference FMax. Existing preferences retain unrelated settings.

## v0.7.2 - 2026-08-09

- Added a 620×420 compact view and a 1340×830 detailed view that share live state. The compact view opens the results editor directly.
- Moved the calculation protocol to 2.1, added distributed routing and refined unreachable FMax handling and wire compatibility.

## v0.7.1 - 2026-08-05

- Used compact indices from Arca SMU 0.3.5 for writable cores and Windows topology for scheduling. Handled disabled dies, missing cores and asymmetric layouts.
- Corrected processor data and write acknowledgements. Added a Windows 10 NUMA fallback and refined results and startup profiles.

## v0.7.0 - 2026-08-02

- Separated calculation decisions from hardware execution. Preserve confirmed voltage windows in session order and check actions and readback.
- Added profile naming, selection, editing and removal with independent CO and FMax controls. Startup uses its own verified local snapshot.
- Distinguished completion from cancellation and failure during FMax recovery. Fixed scheduled tasks, reference drift and voltage display.

## v0.6.2 - 2026-08-01

- Updated to Arca SMU 0.3.4 and extended platform mappings. Skip missed sampling cycles and duplicate timestamps while still checking backwards time and gaps.
- Capture and restore the original per-core offsets including mixed signs. Reports record initial offsets, restored offsets and recovery status.

## v0.6.1 - 2026-08-01

- Updated Arca SMU to 0.3.3 and sampled actual Vcore from a continuous stream instead of starting a process for each sample. Retained the sensor helper fallback.
- Refreshed CPU, cores, threads, SMT and CCD topology on startup and extended Zen 4 and Zen 5 diagnostics.

## v0.6.0 - 2026-07-31

- Recorded per-CCD baselines, per-core ranks and voltage windows across 17 points at 25 MHz spacing within ±200 MHz of the reference FMax.
- Reused one measured ranking and alignment throughout the sweep. Each frequency compares zero offsets with the same aligned layout. Documented platform test coverage.

## v0.5.5 - 2026-07-29

- Added a separate results editor for per-CCD profiles, baseline and aligned results, target voltages and independent FMax changes.
- Added light-load observation and profile storage. The editor previews differences, verifies readback and attempts independent CO and FMax recovery on failure.
- Added opt-in boot application and task state checks.

## v0.5.4 - 2026-07-29

- Separated ranks, reference cores and voltages by CCD. Hardware slots determine membership and both dies advance through voltage-limit rounds together.
- Updated simulated layouts and startup settings. Schema 2 adds topology, rank, reference and `ccd_id` to exported reports.

## v0.5.3 - 2026-07-29

- Added a hardware page for CPU, architecture, CCD, CCX, motherboard, BIOS, firmware and SMU information.
- The first probe saves a read-only snapshot atomically. Refresh and copy are available. A failed refresh retains the last good cache. Added parser and invalidation tests.

## v0.5.2 - 2026-07-29

- Updated Arca SMU from 0.3.0 to 0.3.1 for the read-only `--info` command.
- Refreshed report metadata and build checksums. CO and FMax recovery rules stayed unchanged.

## v0.5.1 - 2026-07-29

- Aligned the sampling controls and renamed Fast to Recommended. Updated tolerances and settling times. New installs default to a CO floor of −40 without replacing saved settings.
- Clarified sampling settings and confirmation before hardware operations.

## v0.5.0 - 2026-07-29

- Restored the missing track in the WPF progress template so the bar below elapsed time follows the run.

## v0.4.3 - 2026-07-28

### Portable packaging

- Published the Windows x64 desktop app as a self-contained single file and embedded a
  pinned, SHA-512-verified official Microsoft .NET 8 runtime. The app, Sensor Helper,
  Workload Helper, and both SMU CLIs now run on machines without a system .NET install.
- Combined the helpers, SMU CLIs, and shared runtime into an embedded component bundle.
  First launch deploys it to a local cache named by the bundle SHA-256; every launch
  verifies the complete file set, sizes, and hashes and repairs missing, changed, or
  unlisted files.
- Reduced the standard ZIP root to `CurveAlign.exe`, `README.txt`, `settings.json`,
  `logs`, and `reports`. The second ZIP adds only the unmodified official PawnIO 2.2.0
  installer and never installs the driver automatically or silently.

### Fixed

- Prevented repeated Save clicks or closing Settings during asynchronous SMU backend
  detection from producing a WPF `DialogResult` state error. Settings now lock while a
  save is in progress and reject duplicate submissions.

## v0.4.2 - 2026-07-28

### Hardware safety and migration completeness

- Hardware Mode is now limited to Windows 10/11 x64 client systems, AMD Ryzen,
  administrator privileges, and at least two Windows-visible physical cores. Eligibility
  is checked both when enabling the mode and immediately before a run; unsupported or
  non-AMD systems do not launch SMU or sensor component probes.
- The hardware write check now owns an exclusive operation state. It shows the current
  all-core CO layout before confirmation, locks competing actions, and defers window close
  until both CO=0 write/read-back passes finish.
- Restored the full `hardware_id + sensor_id + sensor_name` identity while remaining
  compatible with v0.4.1 settings that stored the hardware name. Helper streams now
  validate sensor identity, timestamps, sequence, and update sequence.
- Restored rank in `samples.csv` and completion time in `voltage_profiles.csv`. Failed
  sessions now write exception type, message, and stack details to structured logs, and
  custom sampling rejects NaN and infinite values.
- Restored NUMA topology, sensor polling/refresh/sequence analysis, and a unified read-only
  hardware diagnostic output, with regression tests for sensor, CO-write, and FMax failure
  recovery paths.
- Canonicalized Windows cores by logical-processor order and cross-check the CO count,
  compact enabled-core indices, and SMU physical-slot map before unlock, run, and smoke
  test. Unprovable disabled-core, fused-core, dual-CCD, or processor-group layouts stop
  before a write instead of inheriting a 9800X3D assumption.
- Bound saved rankings to a digest of the Windows installation and CPU identity/topology,
  so another machine with the same core count cannot inherit them. With no usable Vcore,
  CurveAlign now leaves selection empty instead of guessing the first voltage rail; Dry
  Run uses a generic simulated Ryzen identity.
- Added a global single-instance lock so two elevated CurveAlign processes cannot compete
  for the SMU. The selected sensor identity and finite live reading are also re-enumerated
  immediately before a run.
- Windows workload and sensor smoke scripts now enumerate every processor group instead
  of hard-coding group 0 or stopping at 63/64 logical processors. Nulls in damaged
  settings fail safely, while millisecond timestamps and random suffixes keep rapid
  consecutive report and log paths distinct.

## v0.4.1 - 2026-07-28

### Interface clarity

- Removed whole-window `Viewbox` scaling so WPF lays out the interface at the active
  monitor DPI, fixing blurred text, borders, and tables at fractional scale factors.
- Enabled explicit Per-Monitor V2 DPI awareness, layout rounding, device-pixel snapping,
  ClearType, fixed text hinting, integer font sizes, and stable bilingual font fallback.
- Realigned table headers, cells, status labels, and information cards. On highly scaled
  or small work areas, results scroll within the available space instead of shrinking
  the entire interface.
- Matched the horizontal origin of result headers and values, corrected the version
  badge, ranking input, and configuration row spacing, restored the minimize button,
  and moved the compact FMax control into the bottom action bar.
- Added the current reading to each voltage-sensor option and immediately synchronized
  the selected value to the voltage display. The voltage and core-ranking summary boxes
  now share the same height and vertical position as their adjacent buttons.
- Automatically prefer Vcore when no valid saved sensor exists, reducing accidental
  selection of auxiliary board rails. Replaced the native warning message box with a
  WPF card dialog matching the application, with cancel as the keyboard-safe default.
- Unified error, information, risk, phrase, custom-sampling, and CO-floor windows and
  removed user-visible system message boxes. Risk copy is a concise two-line block,
  Continue appears before Cancel, and hazardous actions are never the keyboard default.
- Rebuilt General and About settings with write boundaries, recovery limitations,
  crash/data-loss risk, author Terry577, project home, supported platform, SMU backends,
  and licensing. Enabling and saving Advanced mode now requires a second warning.
- Forced SMU, sensor, and workload child processes to start hidden without a console.
  Settings and all secondary dialogs now reveal only after their first rendered frame,
  eliminating occasional black console or unpainted-window flashes.
- Restored the Python v0.3.4 live-results behavior. Every voltage sample now refreshes
  the active row's test CO, measured voltage, reference voltage, delta, and status;
  baseline, inherited fallback, and target-voltage stages update the table as well.
- Fixed stale current-CO values after restoration. Once restore verification succeeds,
  every displayed row immediately returns to CO=0 so the table matches hardware state.
- Restored the empty-ranking flow: the input remains empty while measured ranking is
  pending, then the actual ranking is filled in and saved. Information and completion
  dialogs again use the v0.3.4 user-facing wording instead of claiming completion.
- Compacted the main window, Settings, and every custom dialog into one tighter spacing
  system. Dialog bodies now size to their content instead of clipping under fixed window
  or line heights.
- Reduced result-table type, row height, and column widths so three target-voltage
  profiles fit without horizontal scrolling. The process-only Status column hides after
  a successful run and returns when the next run starts.

## v0.4.0 - 2026-07-27

### C# / .NET migration

- Migrated the application, domain model, alignment algorithm, state machine, hardware
  adapters, persistence, and diagnostics to C# and .NET 8. The Python, PySide6,
  PyInstaller, pytest, Ruff, and mypy runtime/tooling path has been removed.
- Rebuilt the desktop UI in WPF while retaining the v0.3.4 white visual language,
  information hierarchy, fixed adaptive window, header FMax control, configuration,
  results, live status, actions, and Simplified Chinese / English support.
- Introduced strongly typed ports, immutable records, async/await, cooperative
  cancellation, and centralized restoration across Core, Infrastructure, App, Tools,
  and the two helper processes.
- Kept the long-lived JSON Lines protocols for Sensor Helper and Workload Helper, with
  dedicated adapters for Windows topology, SMU CLI, external workload, settings, and
  reports.

### Interface polish

- Refined the main window with a modern light canvas and white card system, consistent
  radii, borders, shadows, spacing, inputs, tables, and button states while keeping the
  established information hierarchy and control locations.
- Reworked the Settings header, option layout, bilingual labels, and safety notice so
  General, About, and Changelog share one coherent visual language.
- Fixed the embedded changelog appearing as raw Markdown. Headings, lists, emphasis,
  inline and fenced code, quotes, dividers, and clickable links now render correctly.

### Safety and compatibility

- Preserved the `-50..0` CO boundary, fixed `-1` step, full-layout write/readback,
  repeated Hardware Mode consent, independent CO/FMax restoration, and the prohibition
  on unrelated SMU writes.
- Preserved the existing `settings.json` wire keys and report schema v1. Valid v0.3.4
  settings remain readable, and saved settings always return to Dry Run.
- Added deterministic C# regression coverage for full and cancelled Mock sessions,
  restoration, parsers, sampling, settings, and report contracts.

### Build and maintenance

- Added `CurveAlign.sln`, common compiler rules, xUnit tests, a C# diagnostics CLI, and
  a Windows WPF publish/two-ZIP packaging pipeline.
- CI now runs `dotnet restore`, `dotnet format`, `dotnet build`, and `dotnet test`.
  Architecture, development, release, safety, troubleshooting, and screenshot
  documentation now describe v0.4.0.

## v0.3.4 - 2026-07-27

### Interface redesign

- Reorganized the main window into a clearer hierarchy with one white surface, subtle
  borders, consistent spacing, and blue primary actions.
- Rebalanced System overview, Configuration, Core results, Live status, and the action
  bar so all eight core rows remain visible at 1080p with 150% Windows scaling.
- Moved Test FMax into a compact header control and aligned Settings and run-mode badges.
- Gave SMU CLI status more space, reserved two lines in every system card for both
  languages, and distributed the four run options evenly.
- Locked the window to the size selected from the usable screen area. Maximize and
  drag-resizing are disabled while the native Close button remains available.
- Closing during startup detection now hides the window immediately and exits after the
  bounded read-only workers finish safely.
- Target-voltage result headers use four decimal places, such as `1.2000V`. The live
  Status column is removed from a successfully completed final result and restored for
  the next run.
- Disabled automatic stretching of the last result column. Voltage profiles retain equal,
  compact content-based widths and unused table space remains clean.

### Chinese and English

- Added a complete English UI for the main window, tables, settings, parameter dialogs,
  hardware confirmations, risk prompts, target-profile prompts, errors, and run states.
- Added Follow system, Simplified Chinese, and English language choices. Explicit choices
  take priority over system detection and persist in `settings.json`.
- Language changes take effect on the next launch to avoid rebuilding an active window.
- Fixed settings collection overwriting an explicit language choice during start or exit.
- Added this native English changelog; the Settings window now selects the changelog that
  matches the active UI language.

### CI

- Preserved pinned legacy-backend files as raw bytes so line-ending conversion cannot
  cause false SHA-256 failures on Windows runners.
- Limited push CI to `main` and updated official GitHub Actions to Node.js 24 versions.

## v0.3.3 - 2026-07-27

### Cross-device compatibility

- Removed Ryzen 7 9800X3D and eight-core assumptions from diagnostic pass conditions.
- Restricted real hardware mode to Windows 10/11 x64 and rejected unsupported topologies.
- Compared the detected physical-core count with SMU CLI CO output before enabling writes.
- Cleared saved rankings that do not match the current processor's complete core set.
- Added single-core, twelve-core, and mismatched-core-count regression coverage.

### PawnIO package

- Added `CurveAlign-v<version>-win-x64-with-pawnio.zip` beside the standard package.
- Included the unmodified signed PawnIO 2.2.0 installer, provenance, hashes, certificate
  fingerprint, and manual installation instructions.
- CurveAlign never silently installs the kernel driver.

## v0.3.2 - 2026-07-27

### Traceability and settings

- Final Test FMax now keeps both the frequency used for the run and the restored value.
- Added Software Settings with general options, project and author information, licensing
  boundaries, and an embedded changelog.
- Added persistent Advanced mode to skip repeated `I UNDERSTAND` entry without bypassing
  per-run risk confirmation or safety checks.

### Legacy backend

- Added optional compatibility with `rawhide-kobayashi/ryzen-smu-cli v0.1.3`.
- FMax controls are locked for the legacy backend; CO read/write and full-layout
  verification remain available.
- Added strict, separate parsing for legacy terse offsets and core-status output.
- Bundled both pinned backends with their notices, provenance, and licenses.

## v0.3.1 - 2026-07-27

### FMax session control

- Read current FMax automatically with Arca `--get-fmax`.
- Added 25 MHz Test FMax adjustment.
- Re-read and recorded FMax at run start, applied the selected value with read-back
  verification, and restored the original value on completion, stop, or handled failure.
- Recorded original FMax, test FMax, and restoration state in `result.json`.
- Kept CO restoration and FMax restoration independent so one attempt cannot suppress the
  other.

## v0.3.0 - 2026-07-27

### Maintained SMU backend

- Replaced the abandoned original backend with
  `Terry577/Arca-ryzen-smu-cli v0.3.0`.
- Bundled the complete pinned Windows x64 framework-dependent release and verified hashes
  for the executable and native dependency during every build.
- Adapted pure CSV offsets, physical-core status, and enabled-core mapping.
- Retained hidden subprocess execution, absolute paths, `shell=False`, timeouts, exit-code
  checks, full-layout read-back, and one bounded retry.
- Tightened the product CO boundary to the backend-supported negative subset `-50..0`.

## v0.2.7 - 2026-07-27

- Hid SMU CLI, Sensor Helper, and Workload Helper console windows with
  `CREATE_NO_WINDOW` while preserving stdout, stderr, JSON Lines, timeouts, and errors.
- Rewrote README usage, output, troubleshooting, release, architecture, algorithm, and
  safety documentation to match the implemented product.

## v0.2.6 - 2026-07-26

- Simplified the default-voltage profile header to a plain voltage such as `1.2233V`,
  removing the old “Default CO” suffix.

## v0.2.5 - 2026-07-26

- Fixed “Rank by measured voltage and accelerate” being visually checked while the run
  configuration incorrectly forced a full search.
- Preserved explicit opt-out and automatic-ranking behavior.

## v0.2.4 - 2026-07-26

- Fixed inherited search starts that were slightly too negative falling all the way back
  to CO `0`.
- Added stepwise reverse search toward zero and visible inherited/reverse-search states.
- Kept ranking and acceleration strategy recorded in run reports.

## v0.2.3 - 2026-07-26

- Displayed every core as Pending until an empty ranking has actually been measured.
- Moved logs beside reports and changed Windows distribution to a ZIP containing the
  single EXE, blank `settings.json`, and reserved `reports/` and `logs/` directories.

## v0.2.2 - 2026-07-26

- Removed in-place upgrade and legacy-settings migration code.
- Made every release a standalone package and rejected unknown settings fields.

## v0.2.1 - 2026-07-26

- Changed Windows distribution to one `CurveAlign.exe` with embedded Python/Qt, logo,
  backends, helpers, licenses, and dependencies.
- Made the initial core ranking empty. If the user confirms automatic ranking, CurveAlign
  measures all cores, enables measured-voltage acceleration, fills the ranking field, and
  saves it atomically.

## v0.2.0 - 2026-07-26

- Rebuilt the main layout for 1080p at 150% scaling with a pure white surface.
- Added result ordering by quality rank or physical core number without altering algorithm
  order or exported data.
- Added the ARCA logo to the application, taskbar, and executable.
- Enabled native Qt high-DPI rendering for common Windows scaling levels.

## v0.1.19 - 2026-07-26

- Further reduced AVX2 instruction density while keeping every logical thread active.
- Retained BelowNormal priority and yielding so Sensor Helper and the UI can preempt load.
- Removed the user-facing memory-allocation control and fixed the workspace at 5%.

## v0.1.18 - 2026-07-26

- Lowered workload process/thread priority and reduced AVX2 batch frequency.
- Increased Sensor Helper's single-sample timeout from one to three seconds.
- Kept all logical threads continuously participating without periodic sleeping.

## v0.1.17 - 2026-07-26

- Fixed controls occasionally remaining disabled after a run completed.
- Kept workload options editable in idle states and prevented smoke tests from overlapping
  full calculations.

## v0.1.16 - 2026-07-26

- Replaced continuous full-memory AVX2 scanning with a heavily rate-limited 64-byte batch
  per logical thread.
- Rate-limited memory warm-up and rejected incompatible older workload helpers.
- Clarified that 5% memory allocation is not a CPU-load percentage.

## v0.1.15 - 2026-07-26

> **Withdrawn:** this version's built-in workload continuously scanned its full memory
> workspace and proved too aggressive during real undervolt testing.

- Introduced the .NET 8 all-thread AVX2 Workload Helper.
- Added processor-group affinity, memory-page warm-up, readiness checks, heartbeat
  monitoring, and workload metadata in reports.

## v0.1.14 - 2026-07-26

- Replaced four always-visible sampling fields with Fast, Standard, Accurate, and Custom
  profiles.
- Added Low, Medium, High, and Custom CO-floor profiles with explicit risk warnings.
- Added dedicated dialogs for unverified custom sampling and CO limits.

## v0.1.13 - 2026-07-26

- Added automatic Windows administrator elevation.
- Added named sampling profiles and an `HH:MM:SS` run timer.

## v0.1.12 - 2026-07-26

- Loaded SMU CLI and Sensor Helper only from the bundled application resources.
- Added automatic startup component detection and sensor enumeration.
- Removed custom component path fields and documented the current architecture and safety
  model.

## v0.1.11 - 2026-07-25

- Removed the duplicate Result CO column after generating the default-voltage profile.
- Accelerated target profiles by inheriting the previous quality-ranked core's CO.
- Used a 50 mV grid for the first target and 20 mV steps afterwards.

## v0.1.10 - 2026-07-25

- Applied one target reference voltage to every core in each target profile.
- Kept all non-tested cores at the selected negative CO floor during each candidate.
- Verified every complete layout and cleared stale measurement cells between stages.

## v0.1.9 - 2026-07-25

- Added optional target-voltage profile testing after the default alignment.
- Measured the voltage produced by the default CO result before selecting lower targets.
- Added explicit confirmation before entering each lower-voltage profile.

## v0.1.8 - 2026-07-24

Added measured ranking and inherited starting offsets with a retry from zero on overshoot. Displayed the selected candidate consistently after each core.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Locked the first measured reference voltage for the full alignment run.
- Added longer reference sampling and robust voltage estimation.
- Made the table show the complete active CO layout during each candidate.

</details>

## v0.1.7 - 2026-07-24

Locked the global reference using two longer windows and reused it across the remaining cores and candidates.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Cached the reference measurement instead of remeasuring the reference core for every
  one-step candidate.
- Switched the UI to a simple white background and black text.

</details>

## v0.1.6 - 2026-07-24

Used a 10% trimmed mean alongside raw samples and statistics. The table shows the verified live offset layout and the zeros restored at the end.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Added external-workload mode so users can run their own light load while CurveAlign
  continues CO writes and voltage sampling.

</details>

## v0.1.5 - 2026-07-24

Measured the reference once per target core to shorten the search. Simplified the interface to black text on a white background.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Added dynamic reference-core replacement when measured voltage shows that the nominal
  silver core is stronger than the nominal gold core.

</details>

## v0.1.4 - 2026-07-24

Refreshed the reference and full layout for each candidate, discarded stale samples and stopped on implausible starting voltages. The reference strategy later changed in v0.1.7.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Fixed candidate layouts so only the current core changes while every other core remains
  at the selected negative floor.
- Added full-layout read-back verification before sampling.

</details>

## v0.1.3 - 2026-07-24

Added external light-load support while keeping offset layouts, measurements, search and recovery unchanged.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Added the first usable PySide6 product flow with real Sensor Helper sampling and strict
  hardware confirmation.

</details>

## v0.1.2 - 2026-07-24

Compared zero-offset baselines across all cores and selected the measured reference instead of assuming the nominal first-ranked core.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Added the Windows Sensor Helper bridge and unified JSON diagnostics without requiring
  Windows Python at runtime.

</details>

## v0.1.1 - 2026-07-24

Made the negative CO floor configurable from −1 to −50, defaulting to −30. The same floor is used for the baseline and candidate layouts.

<details>
<summary>Original English retrospective, which grouped these changes differently</summary>

- Added pinned official `ryzen-smu-cli`, licenses, provenance, and read-only probes.

</details>

## v0.1.0 - 2026-07-24

- Released the Simplified Chinese PySide6 desktop UI and complete eight-core Dry Run.
- Added manual core ranking, staggered all-thread light load, per-core CO search, and result
  export.
- Added double confirmation for real hardware, read-back after every write, one retry, and
  all-core CO=0 restoration.
- Added a zero-only hardware smoke test and bundled the original pinned backend.
