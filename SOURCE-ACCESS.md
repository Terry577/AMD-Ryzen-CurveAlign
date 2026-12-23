# 源码与重建 / Corresponding source

完整发行包包含 `AMD-Ryzen-CurveAlign-1.0.1-source.zip`，与 Windows 包同名版本的源码包也可单独获取。解压后从根目录运行 `python scripts/build_windows.py --fetch`。需要 .NET SDK 10.0.405、Python 3.10+ 及还原依赖所需的联网或离线缓存。已填充缓存时可使用 `--offline`。下载者可以自行修改、重新构建及再分发适用许可证所覆盖的部分。第三方保留各自声明。

The source ZIP beside the executable contains this application's preferred source, build scripts, lock files, both helpers, the Arca port, ZenStates-Core, the PawnIO module sources and their include files. It is also provided as a separate artifact at no extra cost. Keep these materials available to every recipient for the full life of the binary download. A checkout of the parent Arca tag alone omits its submodule.

## Source map

| Delivered code | Source in the same ZIP | Basis |
|---|---|---|
| Desktop, tools, calculation, persistence, startup, sensors and load | `src/` (including both helper projects), `data/`, `scripts/` | GPL-3.0-only for CurveAlign code |
| Arca | `third_party/ryzen-smu-cli/` and `third_party/ryzen-smu-cli.Tests/` | [0.5.0](https://github.com/Terry577/Arca-ryzen-smu-cli/tree/7c9fd93967011d2008513f1cc27be89e19c29273), GPL-3.0-only |
| ZenStates-Core | `third_party/ZenStates-Core/` including the original Mozilla-covered files | [v1.90](https://github.com/irusanov/ZenStates-Core/tree/999cdb6dec5ccb6dcde37a02ad1d6d878cb55cbf), GPLv3 and individual file notices |
| Sensor modules | `third_party/PawnIO.Modules-0.2.2/` | [e12a858](https://github.com/namazso/PawnIO.Modules/tree/e12a858d952461ee2e919897cacbff7f905fe370) |
| Arca modules | `third_party/PawnIO.Modules-0.2.4/` | [02b58ae](https://github.com/namazso/PawnIO.Modules/tree/02b58aeefddf12dae4d52a78d285ae487536657e) |

## MPL 2.0 sources

The following DLLs are unmodified NuGet assets. Each link identifies the exact repository commit in the package metadata. Download the corresponding source via Code → Download ZIP at the specified commit, or use Git to check out that commit. The complete terms are in `notices/MPL-2.0.txt`. Rebuild the library project in Release for net10.0, except RAMSPDToolkit which uses Release_NDD. Do not redistribute unrelated installer, driver, IDE or sample binaries from upstream snapshots.

- BlackSharp.Core/1.0.7 · [c70b735c6cec123ee8a046ac4a0bc6c606f52cf0](https://github.com/Blacktempel/BlackSharp/tree/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0) · [ZIP](https://codeload.github.com/Blacktempel/BlackSharp/zip/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0)
- DiskInfoToolkit/1.1.2 · [25319eae5781e75bcf141e844ceab2afe94d40ea](https://github.com/Blacktempel/DiskInfoToolkit/tree/25319eae5781e75bcf141e844ceab2afe94d40ea) · [ZIP](https://codeload.github.com/Blacktempel/DiskInfoToolkit/zip/25319eae5781e75bcf141e844ceab2afe94d40ea)
- LibreHardwareMonitorLib/0.9.6 · [3d331e3370efb858411f19511373eff65a218701](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/3d331e3370efb858411f19511373eff65a218701) · [ZIP](https://codeload.github.com/LibreHardwareMonitor/LibreHardwareMonitor/zip/3d331e3370efb858411f19511373eff65a218701)
- RAMSPDToolkit-NDD/1.4.2 · [3b47b960e0830fef344624ad5e389675d5f0a1ce](https://github.com/Blacktempel/RAMSPDToolkit/tree/3b47b960e0830fef344624ad5e389675d5f0a1ce) · [ZIP](https://codeload.github.com/Blacktempel/RAMSPDToolkit/zip/3b47b960e0830fef344624ad5e389675d5f0a1ce)

## Module source, modification and rebuilding

The two versions of the signed modules are distinct. `scripts/inputs.json` identifies every host, original module name, source version and SHA-256. `resources.json` records what was actually compiled into the delivered DLLs. Each `.bin` has a matching `.p` source. Preserve the accompanying COPYING, individual copyright notices and include files. The original compilation recipes are preserved as `upstream-ci.yml`. The compiler itself is a separate tool. Its upstream `_pawn` directory provides Pawn 4.1.7152 sources and packages at the commits above.

1. Build from the module directory with the upstream compiler and recipe, e.g. `pawncc RyzenSMU.p '-iinclude' '-C64' '-;+' '-(+' '-p'`. The compilation result and an officially signed release file are different artifacts.
2. For Arca, the ZenStates project embeds the two CPU modules (`AMDFamily17.bin` and `RyzenSMU.bin`) from `CurveAlignInputs`. Point that MSBuild property at the alternate module directory containing the intended module files. Build `third_party/ryzen-smu-cli/ryzen-smu-cli.csproj` with `dotnet publish -r win-x64 --self-contained false -c Release`. For LHM, replace the corresponding resources under `LibreHardwareMonitorLib/Resources/PawnIo` in the linked LHM source and rebuild the library. Reference the rebuilt library from the helper project.
3. Use the replacement assemblies and matching resource names in the corresponding helper build. For a modified distribution update the input manifest, dependency locks, source list, notices, package policy and checksums to describe the new inputs. The application uses a per-bundle cache, so rebuild the bundle instead of altering extracted files. No CurveAlign signing service, password or online entitlement is needed for rebuilding.
4. The separately installed official driver has its own signature policy. An ordinary local module build does not carry the upstream signature. Use the upstream [contribution and signing process](https://github.com/namazso/PawnIO.Modules/wiki) where required. Do not turn off OS protections. The project imposes no additional restriction on modification or reverse engineering for debugging those modifications.

The official [PawnIO installer](https://pawnio.eu/) and the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) are local prerequisites and are not part of these packages. Legacy is a separately supplied optional backend. See [local compatibility setup](docs/Development.md#legacy) and [third-party notices](THIRD_PARTY_NOTICES.md).
