# AMD Ryzen CurveAlign · 许可与组件 / Licenses and components

Copyright © 2026 CurveAlign contributors, including Terry Liu (Terry577).
第一方代码采用 GPL-3.0-only。你可以按照 GPLv3 复制、修改和再分发。适用法律允许的范围内不提供担保。使用本工具可能引起死机、重启、启动失败或数据丢失。第三方软件、数据库和标识保留各自权利。离线源码、重建命令及下载入口见 SOURCE-ACCESS.md。

CurveAlign is free software under the GNU General Public License, version 3 only. You may redistribute it and modify it under that license. It is provided without warranty to the extent permitted by law. See [LICENSE](LICENSE) for the complete terms. Hardware changes may cause instability or data loss. [SOURCE-ACCESS.md](SOURCE-ACCESS.md) identifies exact source and build materials.

## What the Windows package contains

The framework-dependent, single-file WPF host directly uses Microsoft.Data.Sqlite and SQLitePCLRaw. The local component archive contains a sensor helper, a workload helper and a separate Arca CLI. The CLI references ZenStates-Core directly. The sensor helper references LibreHardwareMonitorLib. `dependencies.json` maps the actual managed and native package assets to their source packages, hashes, licenses and versions. `files.json` also covers application code, runtime configuration and apphosts. `resources.json` identifies the embedded module and device-data resources. Those lists refer to this specific binary distribution.

| Component | Terms, attribution and corresponding materials |
|---|---|
| Arca ryzen-smu-cli 0.5.0+curvealign.1 | Terry577 and contributors. GPL-3.0-only. Unchanged upstream license in `third_party/Arca.LICENSE` in source and `notices/third_party/Arca.LICENSE` in the distribution. This local port retains the 0.5.0 protocol. |
| ZenStates-Core v1.90 | irusanov and contributors. GPLv3, see `third_party/ZenStates-Core/LICENSE` in source and `notices/third_party/ZenStates-Core/LICENSE` in the distribution. Retain individual OpenHardwareMonitor, Michael Möller and LibreHardwareMonitor copyright and MPL 2.0 source headers. |
| PawnIO.Modules | namazso, Steve-Tech and contributors. Signed modules from the 0.2.4 release for ZenStates-Core (2) and content matched to 0.2.2 for LibreHardwareMonitorLib (12). The module sources use LGPL-2.1-or-later, auxiliary files retain their own terms including 0BSD. See `notices/LGPL-2.1.txt` and both source trees. |
| InpOut x64 (historical) | Phil Gibbons / Highresolution Enterprises and logix4u. [Project page](https://www.highrez.co.uk/downloads/inpout32/). The notice in `notices/InpOut.txt` is retained for reference. This branch excludes the native DLL and its driver resources. |
| LibreHardwareMonitorLib 0.9.6 | LibreHardwareMonitor and contributors, including material from OpenHardwareMonitor. See `notices/MPL-2.0.txt` and the upstream `notices/LibreHardwareMonitor.txt`, which also describes components of the full upstream GUI. The Aga.Controls GUI and PawnIO setup executable are not included. |
| BlackSharp.Core 1.0.7, RAMSPDToolkit-NDD 1.4.2, DiskInfoToolkit 1.1.2 | Florian K. and contributors, MPL-2.0. NDD is the build without its own driver resources. For the DiskInfoToolkit port of CrystalDiskInfo see `notices/CrystalDiskInfo-MIT.txt`. The PCI and USB identifier snapshots and BSD-3-Clause option are described in `notices/Device-IDs.txt`. |
| HidSharp 2.6.4 | James F. Bellinger. Apache-2.0, including the original notice in `notices/HidSharp.txt`. |
| Microsoft.Data.Sqlite.Core 10.0.16, System.CommandLine 2.0.16 and System libraries 10.0.16 | Microsoft Corporation, .NET Foundation and contributors. MIT. See `notices/Microsoft-MIT.txt`, `notices/DotNet-MIT.txt` and package-specific notices under `notices/nuget/`. |
| Microsoft .NET apphosts | Framework-dependent Windows x64 hosts produced with SDK 10.0.405. See `notices/DotNet-MIT.txt` and `notices/DotNet-Host-ThirdParty.txt`. Microsoft's separately installed Desktop Runtime and its Windows components retain [Microsoft's terms](https://github.com/dotnet/core/blob/main/license-information-windows.md). No private runtime, WindowsDesktop runtime pack or SDK installer is redistributed. |
| SQLitePCLRaw 2.1.14 | SourceGear, LLC. The bundle, core, provider and lib packages are covered by Apache-2.0, see `notices/Apache-2.0.txt`. The underlying SQLite project [dedicates its engine to the public domain](https://sqlite.org/copyright.html). |

## Changes in this distribution · 2026-12-19

CurveAlign adapts the Arca and ZenStates build projects to .NET 10 x64, supplies deterministic version metadata, updates dependency references and builds the helper as a framework-dependent program. The CPU-only ZenStates build excludes InpOut, direct memory and port access, ancillary memory-controller probes and the SMBus module. The power table retains raw memory clock values. Arca obtains effective CPU clocks from PawnIO counters. On 2026-12-20 CurveAlign adjusted scheduling priority during synchronous telemetry capture to avoid delays on processors occupied by boost probes. The diagnostic package label is corrected for Granite Ridge desktop processors. The xUnit project includes additional driver and package checks. All modified upstream files carry a dated note. PawnIO module code, signed resources and third-party copyright notices are unmodified.

## Separate prerequisites and optional tools

The official [PawnIO](https://pawnio.eu/) system driver is a separately installed product. The local Arca CLI diagnostic was updated on 2026-12-19 to clarify that the installer is separate. PawnIO's [binary licensing](https://github.com/namazso/PawnIO.Modules/wiki/Using-PawnIO-Modules) differs from the module source terms. The optional user-provided Legacy backend is not distributed. Its use remains subject to the original licenses. See [upstream 0.1.3](https://github.com/rawhide-kobayashi/ryzen-smu-cli/tree/39413e27658223b27470196ed0f2b35c1d966899) and its [ZenStates revision](https://github.com/irusanov/ZenStates-Core/tree/878e742980b7e0c92b16612fc3702694ce7d3b38).

No HWiNFO, Ryzen Master SDK, AMD uProf, or other vendor comparison tool is bundled. AMD and Ryzen are trademarks of Advanced Micro Devices, Inc. Product and company names identify compatibility or provenance. No vendor endorsement is implied.
