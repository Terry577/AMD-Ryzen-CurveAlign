# AMD Ryzen CurveAlign

一款独立开发的 Windows 工具，用于 AMD Ryzen 处理器的逐核电压对齐与 Curve Optimizer（CO）调校。

**[下载 Windows x64 版](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/download/v1.0.1/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip)** · [v1.0.1 与 SHA-256](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1) · Windows 10/11 x64 · .NET 10 LTS / WPF · 简体中文 / English

[English README](README.en.md) · [更新日志](CHANGELOG.md) · [使用指南](docs/Guide.md) · [处理器目录](docs/Compatibility.md) · [架构说明](docs/Architecture.md) · [参与开发](docs/CONTRIBUTING.md)

> [!WARNING]
> **驱动提示**　旧版 local.3 在 PawnIO 就绪后首次检测 CPU 时可能静默安装并自动启动 InpOut 驱动。从 local.4 起已移除该依赖，不会卸载已有驱动。
>
> **v1.0.1 正式版未签名，尚待 Ryzen 实机验证。** 下载后请核对发布页上的 SHA-256。开始计算后，程序会临时写入 CO 和 FMax，可能导致死机、重启或数据丢失。请先备份，在专用测试机上从“检测环境”开始。硬锁或断电时可能无法恢复。计算完成后仍需独立验证稳定性。

![CurveAlign 详细界面，逐核查看测试 CO、测量电压、参考电压和电压差](docs/images/curvealign-zh.png)

*截图来自 v1.0.0-local.4 的内置示例。以核心 2 为例，测量值比参考值低 6.6 mV。*

## 一分钟了解

同一颗 Ryzen 上，各个核心达到相近电压所需的 CO 可能不同。CurveAlign 逐个测量核心，为每个 CCD 单独选定参考电压，给出一组可供验证的逐核 CO。计算、报告和历史记录都保存在本机，无需账号或网络连接。

| 想做什么 | 从哪里开始 |
|---|---|
| 找到每个核心的 CO 起点 | **逐核对齐**。指定核心排名，或让程序按实测电压排序。双 CCD 分别对齐。 |
| 试探更低的目标电压 | **负压极限测试**。逐档搜索，可在档位之间停下并保留已完成的结果。 |
| 比较调校前后的变化 | **调校曲线**。在计算确认页勾选额外测量，对比全零、对齐和对齐后再减 8 的电压曲线。 |
| 比较同一颗 CPU 的历次表现 | **体质曲线**。查看最近一次、历史均压最低和最高的完整曲线，也可导入参考曲线。 |
| 观察温度、Boost 和持续负载 | **调校体检**。记录温度、Boost 和稳态表现。体检会施加负载，不写入 CO 或 FMax，也不按温度自动停止。 |
| 复用或调整某次结果 | **应用结果**。逐核编辑 CO，核对 FMax 和配置差异，再确认写入。开机应用需单独启用。 |

## 第一次使用

**从 v1.0.0 升级**　如果启用了开机应用，请先在旧版中关闭。退出旧版后解压到新目录，确认新版检测结果与配置正确后再按需启用。已有设置和历史记录可继续使用。

1. **准备测试机。** 安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) 和[官方 PawnIO](https://pawnio.eu/)。关闭其他调校工具。驱动若被拦截，请停止测试，保留 Windows 安全保护。
2. **解压运行。** 核对[发布页](https://github.com/Terry577/AMD-Ryzen-CurveAlign/releases/tag/v1.0.1)的 SHA-256，将完整 ZIP 解压到仅管理员可修改的新目录。保留旧安装和配置，以管理员权限启动 `AMD-Ryzen-CurveAlign.exe`。
3. **先检测环境。** 核对 CPU 型号、可用核心数、CCD 布局、电压传感器和标准 FMax。若型号未知、读数缺失或布局不符，请停在检测阶段。首次测试请勿启用开机应用。

[使用指南](docs/Guide.md) · [实测结果](docs/Verification.md) · [Windows 实机验收清单](docs/Windows-checklist.md) · [旧版数据迁移与回退](docs/Migration.md)

## 工作原理

1. 记录当前 CO 和 FMax。先测量全核 CO 为 `0` 时的基准，再将待测核心设为 `0`、其余核心设为本轮负压下限，逐个采样。
2. 在每个 CCD 内按排名比较测量值，结合电压容差选出参考核心，锁定本轮参考电压。
3. 逐核尝试候选 CO，检查写入后的读回值和采样质量。达到容差、跨过参考电压或触及下限时，选定该核心的结果。
4. 按需继续测试更低的目标电压，或测量 17 个频点的调校曲线。
5. **有效完成**时尝试恢复原 CO 和型号标准 FMax。**取消、失败或结果无效**时尝试恢复原 CO 和原 FMax。核对恢复状态后，再查看结果或选择应用。

## 系统结构

```mermaid
flowchart LR
    UI[WPF 桌面界面] --> Engine[本地计算引擎]
    Engine -->|测量请求| Run[硬件执行器]
    Run -->|读回与样本| Engine
    Run --> SMU[Arca / CPU SMU]
    Run --> Sensor[电压传感器]
    Run --> Load[负载进程]
    UI --> History[SQLite 本机历史]
    History --> Report[JSON / CSV 报告]
```

在 **软件设置 → 历史** 查看每一步的读回、采样和恢复记录，或导出报告。默认数据目录为 `%ProgramData%\CurveAlign\Local`。日志和备份可能包含硬件信息，备份 ZIP 未整体加密，请私下保存。

## 从源码构建

当前版本为 **v1.0.1**。查看[更新日志](CHANGELOG.md)和[实机测试范围](docs/Verification.md)。

使用 `global.json` 指定的 .NET 10 SDK 和 Python 3.10+，在仓库根目录运行以下命令。

```sh
python scripts/build_windows.py --fetch
python scripts/check_offline.py dist/AMD-Ryzen-CurveAlign-1.0.1-win-x64.zip
```

本地构建默认不签名。Windows 包、对应源码及校验值写入 `dist/`。复现已发布版本请使用[对应标签](https://github.com/Terry577/AMD-Ryzen-CurveAlign/tree/v1.0.1)。[开发与离线构建](docs/Development.md) · [验证记录](docs/Verification.md) · [组件与源码](SOURCE-ACCESS.md)

## 项目沿革与许可

[项目沿革](HISTORY.md)按开发线收录早期版本、开发日志和提交记录。当前版本的变化见[更新日志](CHANGELOG.md)。

CurveAlign 自有代码采用 [GPLv3](LICENSE)，在适用法律允许的范围内不提供担保。[第三方声明](THIRD_PARTY_NOTICES.md) · [安全说明](docs/SECURITY.md) · [文档目录](docs/README.md)

AMD 和 Ryzen 是 Advanced Micro Devices, Inc. 的商标。本项目由 Terry577 独立开发，与 AMD 无隶属关系。
