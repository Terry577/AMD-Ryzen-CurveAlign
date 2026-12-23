# 构建与测试 / Development

[文档目录 / Docs](README.md) · [Architecture](Architecture.md) · [Contributing](CONTRIBUTING.md) · [Source access](../SOURCE-ACCESS.md)

`v1.0.1` 提供独立的[源码和校验值](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1)。请使用与构建版本相同的校验脚本。

To reproduce `v1.0.1`, use its [source archive and checksums](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1) and run the verifier included with that version.

## 目录 / Repository layout

| 路径 / Path | 职责 / Responsibility |
|---|---|
| `src/CurveAlign.App` | WPF 桌面界面、交互与启动 / Desktop UI, confirmation and startup |
| `src/CurveAlign.Core` | 配置、领域模型与接口 / Configuration, models and interfaces |
| `src/CurveAlign.Calculation.Engine` | 参考电压、逐核搜索和曲线 / Reference selection, search and curves |
| `src/CurveAlign.Infrastructure` | 硬件访问、组件部署、本机历史与报告 / Hardware, deployment, history and reports |
| `src/CurveAlign.SensorHelper` | 传感器采样 / Sensor readings |
| `src/CurveAlign.WorkloadHelper` | 负载与探测 / Workloads and probes |
| `src/CurveAlign.Tools` | 命令行诊断 / CLI diagnostics |
| `data/` · `scripts/` | 型号、输入清单、构建与校验 / Profiles, manifests, packaging and checks |
| `third_party/` · `notices/` | 第三方源码、测试与声明 / Third-party sources, tests and notices |

## Windows 回归测试 / Windows regression tests

完成下方锁定还原与 Release 构建后，执行 `python scripts/check_windows_ui.py` 检查中英文截图。另在可信的 Windows 管理员终端执行 `python scripts/check_windows_safety.py` 检查隔离的本机数据库、计算与恢复。后者需要管理员权限来设置临时数据库的 ACL。两项均无需真实驱动或负载。

After locked restore and a Release build, run `python scripts/check_windows_ui.py` for both languages. Run `python scripts/check_windows_safety.py` from a trusted Windows administrator shell for the disposable database ACLs, calculation and recovery tests. Both tests run without hardware drivers or workloads.

Windows CI 在托管环境执行这两套测试。硬件端口由内存对象模拟，恢复记录和快照使用临时目录。CI 不执行 Ryzen 写入、驱动安装或计划任务注册。

Windows CI also runs `python scripts/check_windows_ui.py --packaged` after packaging to test the single-file executable in both languages. It uses simulated hardware and a temporary data directory. These tests do not install drivers, write to a Ryzen CPU or register scheduled tasks.

## 构建 / Build

使用 `global.json` 指定的 .NET 10 SDK（10.0.405）与 Python 3.10+，从源码根目录执行。macOS 或 Linux 可用 `python3`。常规构建覆盖七个项目，硬件辅助组件由分发脚本单独发布并打包。复现发行版本请使用对应源码 ZIP 或 [v1.0.1](https://github.com/Terry577/AMD-Ryzen-CurveAlign/tree/v1.0.1) 标签。

Use the .NET 10 SDK pinned in `global.json` and Python 3.10+ from the source root. Substitute `python3` where appropriate. The solution builds seven projects. Use the packaging script to assemble the hardware components and the full Windows distribution. To reproduce the release, start from its source ZIP or matching tag.

```sh
python scripts/check_offline.py
dotnet restore CurveAlign.sln --locked-mode
dotnet build CurveAlign.sln -c Debug --no-restore
dotnet build CurveAlign.sln -c Release --no-restore
python scripts/prepare_inputs.py --fetch
dotnet restore third_party/ryzen-smu-cli.Tests --locked-mode
dotnet test third_party/ryzen-smu-cli.Tests -c Release --no-restore
python scripts/build_windows.py
python scripts/check_offline.py dist/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip
```

首次打包可直接执行 `python scripts/build_windows.py --fetch`，它会获取并核对锁定的输入。`dist/` 包含 Windows 包、源码包和两份 SHA-256。为离线重建准备好 SDK、NuGet 包缓存与 `.inputs/` 后，运行下列命令。联网依赖审计请另行执行。

For a first package, `python scripts/build_windows.py --fetch` acquires and verifies the pinned inputs. Find the Windows ZIP, source ZIP and both SHA-256 files in `dist/`. Once the SDK, NuGet cache and `.inputs/` are available, rebuild offline as shown below. Run dependency audits separately with current advisory data.

```sh
python scripts/build_windows.py --offline
python scripts/check_offline.py dist/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip
```

`scripts/inputs.json` 记录外部输入。增删或移动文件时，先暂存已审查的文件，再运行 `python scripts/index_sources.py` 并检查、暂存 `scripts/source-files.txt`。分发包中的 `sensor-helper/` 和 `workload-helper/` 是运行时路径。

See `scripts/inputs.json` for pinned inputs. Stage only reviewed additions, moves and removals. Run `python scripts/index_sources.py` and review and stage `scripts/source-files.txt`. Keep the runtime paths `sensor-helper/` and `workload-helper/` in the component bundle.

## Legacy

默认 Arca 源于 0.5.0，支持 FMax、调校曲线、硬件信息和重负载遥测。Legacy 0.1.3 x64 仅供本机兼容，不随包分发。切换前先关闭开机应用。若旧设置已指定 Legacy，缺件时对应操作会停止。

Arca is the default backend. Legacy 0.1.3 x64 is optional and excluded from the distribution. Disable **Startup apply** before switching backends. If a saved configuration requires Legacy, missing files will stop that operation.

仅在持有可合法使用的原文件时，在解压后的 Windows 包目录运行以下命令。替换示例中的原文件目录。

Only if you have the original files and permission to use them, replace the sample path and run this command from the extracted Windows distribution.

```powershell
python .\scripts\prepare_legacy.py --source "D:\Previous\ryzen-smu-cli-legacy" --application .
```

脚本核对哈希，在 `local-backends/legacy-0.1.3/` 生成 .NET 10 运行配置。它不复制旧 32 位驱动、不启动旧程序、不切换设置。旧 DLL 仍含 WinRing0 资源，需要独立 Windows 验证。Legacy 不支持 FMax，重负载遥测仍使用 Arca。若系统阻止加载请停止，不要分发本地兼容目录。

The script verifies hashes and prepares a local .NET 10 configuration under `local-backends/legacy-0.1.3/`. It skips the old 32-bit driver and leaves the app settings unchanged. It does not launch the old program. The DLL still contains WinRing0 resources and requires separate Windows validation. Legacy lacks FMax support. Heavy-load telemetry still uses Arca. Stop if Windows blocks loading. Keep the compatibility directory private.
