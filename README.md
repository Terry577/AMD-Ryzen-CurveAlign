# CurveAlign

Windows x64 上的 AMD Ryzen 逐核 Curve Optimizer 调校工具。桌面界面、计算引擎和历史记录都在本机运行。Debug 和 Release 均可离线使用。

**1.0.0-local.3 是未签名的开发预览。** 还没有在实体 Ryzen 电脑上完成验证。请先阅读[验证记录](docs/Verification.md)。不要在日常主机上尝试写入或启用开机应用。写入错误的 CO 或 FMax 可能导致冻结、重启、启动失败和数据丢失。关闭程序、崩溃和断电后的状态无法保证。计算完成不等于稳定性认证。

[GPL-3.0-only](LICENSE) · [源码与重建](SOURCE-ACCESS.md) · [English](README.en.md) · [开发记录](CHANGELOG.md) · [来源与架构](docs/Architecture.md) · [迁移和回退](docs/Migration.md) · [组件声明](THIRD_PARTY_NOTICES.md)

## 第一次查看

1. 在隔离的 Windows 10 或 11 x64 测试机上保存工作，关闭其他调校工具。使用管理员控制、普通用户不可修改的安装目录。不要覆盖旧版。检查原有计划任务，保留原始配置和备份。
2. 预装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) 的受支持补丁和[官方 PawnIO](https://pawnio.eu/)。可提前准备好安装程序并核验发布者与签名。软件不会自行下载或安装。保持 Windows 安全保护开启。若系统拒绝载入驱动，请停止相关操作。
3. 解压本地开发包，检查主程序 SHA-256 后启动 `CurveAlign.exe`。主程序请求管理员权限。先只执行环境检测，核对 CPU、可操作的核心数、CCD 布局、传感器和标准 FMax。未知型号禁止自动计算。
4. 需要查看调校曲线时，在计算确认页勾选本次额外测量，或在软件设置中更改默认值。该选项默认关闭。额外测量会增加负载与运行时间，每个 CCD 包含 17 个频点、4 种布局和至少 136 个采样窗口。

## 功能边界

| 功能 | 本地行为 |
|---|---|
| 逐核对齐、负压极限 | 本地目录决定标准 FMax。引擎给出下一步，硬件执行器限制范围，逐步验证读回。 |
| 应用结果 | 加载、重命名、切换和删除配置不写 CPU。手动应用需要确认。开机快照已启用时，确认框会说明联动字段。 |
| 调校曲线 | 同一环境同一完整测量，显示 CO=0、对齐、对齐−8。选择点只预览，组合写入需使用 Arca。 |
| 体质比较 | 显示本机最近一次和历史均压最低、最高的完整曲线。单个样本只画一条。参考文件单独去重保存，以紫线显示。刷新隐藏，选中后点 × 可删除。 |
| 调校体检 | 保留实时趋势、Boost 和稳态检查。体检可启动负载，不写入 CO 或 FMax。最多保存 20 份报告。 |
| 计算历史 | 软件设置 → 历史。可查状态、步数、版本、恢复读数及关联数量，导出完整记录或删除单次计算。 |
| 备份 | 软件设置中的备份页可导出 ZIP。内含硬件数据和机器绑定材料，请私下保存。 |

## 从源码构建

需要 `global.json` 指定的 .NET 10 SDK 和 Python 3.10+。以下命令从仓库根目录运行，macOS 或 Linux 可将 `python` 换为 `python3`。普通解决方案构建覆盖桌面等七个项目。完整分发还会构建独立的 Arca、ZenStates-Core 及用于审查的工具。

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

打包也可直接运行 `python scripts/build_windows.py --fetch`。仅构建时获取锁定的 NuGet 依赖和两项外部输入。后者缓存于 `.inputs/`，哈希及来源见 `scripts/inputs.json`。已填充 SDK、NuGet 和输入缓存的机器可用 `python scripts/build_windows.py --offline` 正式离线重建。建议在联网环境另做依赖安全审计。`dist/` 内有 Windows 包、源码包和各自的 SHA-256。用户运行时无需 Python、SDK、网络或私有服务。

完整解压 Windows 包，使用 `CurveAlign.exe` 启动。第三方声明、源码、校验工具和摘要应随包保留。见 [验证步骤](docs/Verification.md) 和 [Windows 验收表](docs/Windows-checklist.md)。软件设置中可离线查看许可、无担保声明和重建方法。

## 本地 Legacy 兼容入口

默认 Arca 由 0.5.0 源码迁移至 .NET 10，支持 FMax、调校曲线、硬件信息和重负载遥测。Legacy 只作用户主动选择的兼容路径，不随包分发。已有旧设置若指定 Legacy，缺件时会提示并停止对应操作。要换后端，先关闭已有的开机应用。

若确实持有可合法使用的原版 Legacy 0.1.3 x64 文件，可在解压目录运行以下命令。将示例源目录改为自己保存的文件夹。

```powershell
python .\scripts\prepare_legacy.py --source "D:\Previous\ryzen-smu-cli-legacy" --application .
```

脚本只在本地创建 `local-backends/legacy-0.1.3/`，核对原文件哈希，生成 .NET 10 运行配置，不复制旧 32 位驱动，不改用户设置，不执行旧程序。旧 DLL 仍含 WinRing0 资源。此兼容组合须另做 Windows 验证，无法加载时应停止。不要把该目录加入新项目、分发包或镜像。Legacy 不支持 FMax，重负载遥测继续依赖 Arca。

## 本机数据

默认根目录为 `%ProgramData%\CurveAlign\Local`。应用依赖 Windows 权限控制、DPAPI、单实例和恢复标志。计算记录、数据库和日志含硬件信息，并非全部加密。备份 ZIP 也没有整体加密。不要将这些文件提交到代码仓库。

## 许可与项目沿革

第一方代码按 [GPL-3.0-only](LICENSE) 提供，适用法律允许的范围内不提供担保。第三方和品牌声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。详见[原项目版本索引](HISTORY.md)、[贡献说明](CONTRIBUTING.md)及[安全说明](SECURITY.md)。
