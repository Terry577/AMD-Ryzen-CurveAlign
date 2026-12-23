# AMD Ryzen CurveAlign

An independent tool for per-core voltage alignment and Curve Optimizer (CO) tuning on AMD Ryzen processors.

**[Download for Windows x64](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/download/v1.0.1/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip)** · [v1.0.1 and SHA-256](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1) · Windows 10/11 x64 · .NET 10 LTS / WPF · 简体中文 / English

[简体中文](README.md) · [Changelog](CHANGELOG.en.md) · [User guide](docs/Guide.en.md) · [CPU catalog](docs/Compatibility.md) · [Architecture (中文)](docs/Architecture.md) · [Contributing](docs/CONTRIBUTING.md)

> [!WARNING]
> **Driver notice**　Once PawnIO is available, CPU detection in the old local.3 preview can silently install an automatic InpOut driver service. Starting with local.4, CurveAlign no longer uses this driver and leaves existing services untouched.
>
> **The 1.0.1 release is unsigned and still needs testing on Ryzen hardware.** Check the SHA-256 on the release page before running it. Starting a calculation temporarily changes CO and FMax. Unstable settings can cause freezes, resets or data loss. Back up your work and start with **Detect** on a dedicated test PC. A hard lock or power loss can prevent recovery. Always validate stability independently.

![CurveAlign detailed view showing the CO, measured voltage, reference voltage and difference for each core](docs/images/curvealign-en.png)

*This screenshot uses the built-in sample data from v1.0.0-local.4. Core 2 measures 6.6 mV below the reference.*

## At a glance

Cores on the same Ryzen CPU can need different CO offsets to reach similar voltages. CurveAlign measures one core at a time, selects a reference voltage for each CCD and produces a set of offsets for you to test. Calculations, reports and history stay on your PC. You can run the app offline without an account.

| What you want to do | Where to start |
|---|---|
| Find a starting CO for each core | **Per-core alignment** uses your chosen ranking or ranks cores by measured voltage. Each CCD has its own reference. |
| Explore lower voltage targets | **Voltage-limit profiles** test lower targets in stages. Stop between stages to keep the completed profiles. |
| Compare voltages before and after tuning | **Tuning curves** plot three sets of measurements. Opt in at confirmation to compare zero CO, aligned CO and aligned CO minus eight. |
| Compare runs on the same CPU | **Quality curves** show the latest complete curve and those with the lowest and highest mean voltages. Import a reference curve for comparison. |
| Observe temperature, Boost and sustained load | **Tuning checkup** records trends and evaluates steady state. It can apply load without writing CO or FMax. Temperature readings do not trigger an automatic stop. |
| Reuse or adjust a result | **Apply result** lets you edit individual offsets and review FMax and other changes before confirming a write. Enable **Startup apply** separately. |

## First run

**Upgrading from v1.0.0?** If you use startup apply, disable it in the previous version first. Close the old app, extract the new ZIP to a separate directory and check detection and settings before enabling it again. Local settings and history carry over.

1. **Prepare a test PC.** Install the [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and the official [PawnIO driver](https://pawnio.eu/). Close other tuning tools. If Windows blocks a driver, stop and leave security features enabled.
2. **Extract the full ZIP.** Verify its SHA-256 against the [release](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1). Choose a new directory writable only by administrators. Keep your previous installation and settings. Launch `AMD-Ryzen-CurveAlign.exe` as administrator.
3. **Select Detect.** Check the CPU model, usable cores, CCD layout, voltage sensor and standard FMax. Stop if the model is unknown, a reading is missing or the layout is wrong. Leave **Startup apply** disabled for the first test.

[User guide](docs/Guide.en.md) · [Windows test results](docs/Verification.en.md) · [Migration and rollback (中文)](docs/Migration.md)

## How it works

1. Record the original CO and FMax. Measure a baseline with all offsets at `0`, then sample each core at `0` with the others at the selected CO floor.
2. Compare measurements in rank order within each CCD. Select a reference core using the voltage tolerance and keep that reference voltage fixed for the run.
3. Try candidate offsets one core at a time. Check the hardware readback and sample quality. Select the result when the voltage falls within tolerance, crosses the reference or the offset reaches the floor.
4. Optionally test lower voltage targets or collect tuning curves at 17 frequencies.
5. **A valid run** attempts to restore the original CO and the CPU model's standard FMax. If you **cancel** or the run **fails or returns an invalid result**, the app tries to restore the original CO and original FMax. Check the recovery status before deciding whether to apply a result.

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

The current version is **v1.0.1**. See [what changed](CHANGELOG.en.md) and [which paths have been tested](docs/Verification.en.md).

Install the .NET 10 SDK pinned in `global.json` and Python 3.10+. Run these commands from the repository root.

```sh
python scripts/build_windows.py --fetch
python scripts/check_offline.py dist/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip
```

The Windows package, corresponding source and checksums appear in `dist/`. Use the [matching tag](https://github.com/Terry577/AMD-Ryzen-CurveAlign/tree/v1.0.1) to rebuild the release. Local builds are unsigned by default. [Development and offline builds](docs/Development.md) · [Verification notes](docs/Verification.en.md) · [Source map](SOURCE-ACCESS.md)

## History and license

[Project history](HISTORY.md) groups early versions, development logs and commits by project. See the [changelog](CHANGELOG.en.md) for current releases.

CurveAlign code is licensed under the [GNU GPLv3](LICENSE), without warranty to the extent permitted by law. [Third-party notices](THIRD_PARTY_NOTICES.md) · [Security](docs/SECURITY.md) · [Documentation](docs/README.md)

AMD and Ryzen are trademarks of Advanced Micro Devices, Inc. This project is independent of AMD and is not endorsed by AMD.
