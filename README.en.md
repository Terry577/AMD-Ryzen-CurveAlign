# CurveAlign

An offline Windows x64 tool for per-core Curve Optimizer tuning on AMD Ryzen. The desktop interface, calculation engine and history all run on the same computer.

**Unsigned development preview 1.0.0-local.3.** Physical Windows Ryzen testing is pending. Do not enable boot application or use hardware writes on a daily-use PC. Incorrect settings can cause freezes, restarts, boot failures or data loss. Save your work, avoid concurrent tuning tools and use a separate administrator-controlled directory. A completed calculation does not certify stability.

## Installation and build

Install the x64 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and the official [PawnIO driver](https://pawnio.eu/) separately. Their installers can be prepared offline. Check publisher signatures and keep OS protection enabled. Stop if a driver is blocked. Extract the complete distribution to a trusted directory. Only the build process fetches dependencies.

Use SDK 10.0.405 and Python 3.10+ from the repository root. Use `python3` where applicable.

```sh
python scripts/prepare_inputs.py --fetch
dotnet restore CurveAlign.sln --locked-mode
dotnet build CurveAlign.sln -c Debug --no-restore
dotnet build CurveAlign.sln -c Release --no-restore
dotnet restore third_party/ryzen-smu-cli.Tests --locked-mode
dotnet test third_party/ryzen-smu-cli.Tests -c Release --no-restore
python scripts/build_windows.py
python scripts/check_offline.py dist/CurveAlign-1.0.0-local.3-win-x64.zip
```

Alternatively use `python scripts/build_windows.py --fetch`. After populating the NuGet cache and `.inputs/`, `python scripts/build_windows.py --offline` uses local caches and skips online vulnerability auditing. Run a separate connected audit before distribution. The `dist/` directory contains the Windows ZIP, corresponding source ZIP and SHA-256 files. Keep the source, notices and manifests with the application.

The default backend is the .NET 10 port of Arca 0.5.0. A user who already has a lawfully obtained Legacy 0.1.3 x64 folder may prepare a private optional compatibility directory. From the extracted distribution run the command below with your own source directory.

```powershell
python .\scripts\prepare_legacy.py --source "D:\Previous\ryzen-smu-cli-legacy" --application .
```

This stages only pinned local inputs and a .NET 10 runtime configuration. It does not run the old CLI or change the backend setting. The original CLI DLL contains WinRing0 resources. Do not redistribute this folder. This compatibility path still requires Windows validation. A missing or invalid Legacy installation stops the affected operation. Disable startup application before changing backend. Legacy lacks FMax support. Heavy telemetry still uses Arca.

On a dedicated Windows 10/11 x64 test machine, verify the hash of CurveAlign.exe, review the administrator prompt and inspect the environment first. Compare the CPU model, operational core count, CCD mapping, sensor and standard FMax against the hardware. Leave startup application disabled during initial validation.

## Local data

Settings, SQLite history, audit logs, reports, recovery state, protected checkups and startup snapshots live in `%ProgramData%\CurveAlign\Local`. The backup ZIP includes machine-specific information and is not encrypted as a whole. Keep it private. Imported v2 reports can add reviewed alignment and complete limit profiles. They do not change the active profile, startup settings or hardware. Reference curves are stored separately and only appear as comparison overlays. The History tab lists completed and interrupted runs and exports decisions, evidence and reconstructed reports. To validate a private backup, run `python restore_backup.py backup.zip` in the distribution directory. Add `--stage NEW_DIRECTORY` to extract to a new folder for manual review on the original machine.

A valid run restores original CO and standard FMax. Cancellation, errors and invalid results target the initial CO and FMax. If recovery is unverified, review live readings before allowing further writes. Startup must be enabled separately. A crash or power loss can interrupt recovery.

[Changelog](CHANGELOG.en.md) · [Third-party notices](THIRD_PARTY_NOTICES.md) · [Migration](docs/Migration.md) · [Verification](docs/Verification.md)

CurveAlign code is available under [GPL-3.0-only](LICENSE) without warranty to the extent permitted by law. See [source access](SOURCE-ACCESS.md), [history](HISTORY.md), [contributing](CONTRIBUTING.md) and [safety](SECURITY.md).
