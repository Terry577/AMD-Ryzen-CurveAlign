# ADR-020: Migrate the product to C# and WPF

Status: Accepted
Date: 2026-07-27

## Context

CurveAlign v0.3.4 used Python 3.12, PySide6, PyInstaller, and two .NET 8 helper
processes. The main window and alignment engine had grown large, deployment carried two
managed runtimes, and Windows-native behavior crossed several language boundaries.

Version 0.4.0 must retain the existing UI and safety behavior while migrating the whole
product to C#.

## Decision

- Use .NET 8 and WPF for the Windows desktop application.
- Split the solution into Core, Infrastructure, App, Tools, and Tests projects.
- Keep Sensor Helper and Workload Helper as isolated .NET processes.
- Preserve the existing JSON Lines protocols, report schema version 1, CO/FMax limits,
  full-layout verification, and restoration semantics.
- Replace Qt signals with strongly typed engine events and `SynchronizationContext`
  dispatch.
- Replace Python tooling and tests with a C# diagnostic CLI and xUnit.
- Preserve the v0.3.4 visual hierarchy and use a fixed logical WPF canvas scaled to the
  available work area.

## Consequences

The product requires only the .NET 8 runtime, has one language and toolchain across the
main program and helpers, and gains compile-time nullability and analyzer enforcement.
WPF remains Windows-only. The migration does not add crash recovery, temperature
protection, stability certification, or new SMU write commands.
