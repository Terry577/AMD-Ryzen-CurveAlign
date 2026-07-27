# ADR-021: Embed one verified private .NET runtime

## Status

Accepted for v0.4.3.

## Context

The WPF application, Sensor Helper, Workload Helper, Arca SMU CLI, and legacy SMU CLI
all require .NET 8. A framework-dependent release failed on otherwise compatible
machines without a system .NET installation. Publishing every process self-contained
would duplicate the runtime several times and make the portable archive unnecessarily
large.

The requested distribution also has a deliberately small visible layout: one executable,
one README, settings, logs, and reports, with a second archive that only adds the PawnIO
installer.

## Decision

- Publish `CurveAlign.exe` as a Windows x64 self-contained compressed single file.
- Download the official Microsoft .NET 8 x64 runtime at build time and verify its pinned
  SHA-512 before use.
- Keep the two helpers and both SMU CLIs framework-dependent, but package them with one
  shared private runtime inside an embedded ZIP resource.
- Generate a manifest containing every embedded component path, byte length, and SHA-256.
- Name the deployed cache directory with the SHA-256 of the whole bundle and validate the
  complete deployed file set on every launch.
- Reject unsafe paths, duplicate or unlisted archive entries, reparse points, changed
  files, and bundles above the expansion limit. Re-extract an invalid cache atomically.
- Launch every framework-dependent child with explicit `DOTNET_ROOT`,
  `DOTNET_ROOT_X64`, and `DOTNET_MULTILEVEL_LOOKUP=0`.
- Do not automatically run or install PawnIO.

## Consequences

Users do not need to install .NET, while the backend processes share one runtime instead
of carrying duplicate copies. The first launch performs a one-time extraction and later
launches perform integrity checks, so startup work is higher than a loose-file package.
Component versions create separate content-addressed cache directories; old cache
directories may be removed manually while CurveAlign is closed.

The release build now depends on the pinned Microsoft runtime download remaining
available and fails closed if its SHA-512 changes. The application still requires a
supported Windows x64 environment and PawnIO for the default hardware backend.
