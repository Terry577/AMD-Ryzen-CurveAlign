# CurveAlign

Per-core voltage alignment and Curve Optimizer (CO) tuning for AMD Ryzen.

**[Download the Windows x64 preview](https://github.com/Terry577/CurveAlign/releases/download/v1.0.0-local.3/CurveAlign-1.0.0-local.3-win-x64.zip)** · [v1.0.0-local.3 and SHA-256](https://github.com/Terry577/CurveAlign/releases/tag/v1.0.0-local.3) · Windows 10/11 x64 · .NET 10 LTS / WPF · 简体中文 / English

[简体中文](README.md) · [Changelog](CHANGELOG.en.md) · [User guide](docs/Guide.en.md) · [CPU catalog](docs/Compatibility.md) · [Architecture (中文)](docs/Architecture.md) · [Contributing](docs/CONTRIBUTING.md)

> [!WARNING]
> **Driver notice**　Once PawnIO is available, CPU detection in the published local.3 ZIP can silently install an automatic InpOut driver service. Use a build from this branch for testing. It removes the dependency and leaves existing services untouched. The published ZIP is unchanged.
>
> **Physical validation of this unsigned preview is incomplete.** Starting a calculation temporarily changes CO and FMax. Unstable settings can cause freezes, resets or data loss. Back up your work and start with **Detect environment** on a dedicated test PC. A hard lock or power loss can prevent recovery. Always validate stability independently.

![CurveAlign detailed view showing the CO, measured voltage, reference voltage and difference for each core](docs/images/curvealign-en.png)

*The app's built-in sample data illustrates how to read the table. Core 2 measures 6.6 mV below the reference.*

## At a glance

Cores on the same Ryzen CPU can need different CO offsets to reach similar voltages. CurveAlign measures one core at a time, selects a reference voltage for each CCD and produces a set of offsets for you to test. Calculations, reports and history stay on your PC. You can run the app offline without an account.

| What you want to do | Where to start |
|---|---|
| Find a starting CO for each core | **Per-core alignment** uses your chosen ranking or ranks cores by measured voltage. Each CCD has its own reference. |
| Explore lower voltage targets | **Voltage-limit profiles** test lower targets in stages. Stop between stages to keep the completed profiles. |
| Compare voltages before and after tuning | **Tuning curves** plot three sets of measurements. Opt in at confirmation to compare zero CO, aligned CO and aligned CO minus eight. |
| Compare runs on the same CPU | **Quality curves** show the latest complete curve and those with the lowest and highest mean voltages. Import a reference curve for comparison. |
| Observe temperature, Boost and sustained load | **Tuning checkup** records trends and evaluates steady state. It can apply load without writing CO or FMax. |
| Reuse or adjust a result | **Apply result** lets you edit individual offsets and review FMax and other changes before confirming a write. Enable **Startup apply** separately. |

## First run

1. **Prepare a test PC.** Install the [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and the official [PawnIO driver](https://pawnio.eu/). Close other tuning tools. If Windows blocks a driver, stop and leave security features enabled.
2. **Extract the full ZIP.** Verify its SHA-256 against the [release](https://github.com/Terry577/CurveAlign/releases/tag/v1.0.0-local.3). Choose a new directory writable only by administrators. Keep your previous installation and settings. Launch `CurveAlign.exe` as administrator.
3. **Select Detect environment.** Check the CPU model, usable cores, CCD layout, voltage sensor and standard FMax. Stop if the model is unknown, a reading is missing or the layout is wrong. Leave **Startup apply** disabled for the first test.

[User guide](docs/Guide.en.md) · [Windows test checklist (中文)](docs/Windows-checklist.md) · [Migration and rollback (中文)](docs/Migration.md)

## How it works

1. Record the original CO and FMax. Measure a baseline with all offsets at `0`, then sample each core at `0` with the others at the selected CO floor.
2. Compare measurements in rank order within each CCD. Select a reference core using the voltage tolerance and keep that reference voltage fixed for the run.
3. Try candidate offsets one core at a time. Check the hardware readback and sample quality. Select the result when the voltage falls within tolerance, crosses the reference or the offset reaches the floor.
4. Optionally test lower voltage targets or collect tuning curves at 17 frequencies.
5. **This branch defaults to the original CO and FMax.** Confirm the measured pre-run FMax. If it differs from the catalog value, you can opt in to the catalog FMax for a valid result on this run only. Cancellation, timeout, failure and invalid results still target the original values. Check the final readback. Published local.3 uses the catalog FMax on success.

## Architecture

```mermaid
flowchart LR
    UI[WPF desktop] --> Engine[Local calculation engine]
    Engine -->|Measurement request| Run[Hardware executor]
    Run -->|Readback and samples| Engine
    Run --> SMU[Arca / CPU SMU]
    Run --> Sensor[Voltage sensor]
    Run --> Load[Workload helper]
    UI --> History[Local SQLite history]
    History --> Report[JSON / CSV reports]
```

Use **Settings → History** to inspect readbacks, samples and recovery records or export a report. Local data lives under `%ProgramData%\CurveAlign\Local` by default. Keep logs and backups private. They may contain hardware identifiers and the backup ZIP is not encrypted as a whole.

## Build from source

Install the .NET 10 SDK pinned in `global.json` and Python 3.10+. Run these commands from the repository root.

```sh
python scripts/build_windows.py --fetch
python scripts/check_offline.py dist/CurveAlign-1.0.0-local.3-win-x64.zip
```

The Windows package, corresponding source and checksums appear in `dist/`. Use the [matching tag](https://github.com/Terry577/CurveAlign/tree/v1.0.0-local.3) to rebuild the published preview. [Development and offline builds](docs/Development.md) · [Verification notes (中文)](docs/Verification.md) · [Source map](SOURCE-ACCESS.md)

## History and license

[Project history](HISTORY.md) groups early versions, development logs and commits by project. See the [changelog](CHANGELOG.en.md) for current releases.

CurveAlign code is licensed under [GPL-3.0-only](LICENSE), without warranty to the extent permitted by law. [Third-party notices](THIRD_PARTY_NOTICES.md) · [Security](docs/SECURITY.md) · [Documentation](docs/README.md)
