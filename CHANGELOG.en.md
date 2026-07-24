# ARCA release history

Technical changes by historical tag. Hardware, packaging and compatibility notes apply to the version shown. See the [current project](https://github.com/Terry577/CurveAlign) for current instructions.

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
