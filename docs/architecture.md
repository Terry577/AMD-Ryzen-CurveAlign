# CurveAlign v0.4.3 架构

v0.4.0 将主程序从 Python/PySide6 完整迁移到 C#/.NET 8/WPF，同时保持 v0.3.4
界面结构、算法语义、Helper 协议、报告 schema 和硬件安全边界。

## 解决方案结构

```text
CurveAlign.sln
├── src/CurveAlign.Core/            领域模型、端口、算法、状态机、恢复
├── src/CurveAlign.Infrastructure/  SMU、传感器、负载、拓扑、设置、报告、Mock
├── src/CurveAlign.App/             WPF、ViewModel、双语、确认和产品装配
├── src/CurveAlign.Tools/           Mock 与只读诊断命令
├── sensor-helper/                  LibreHardwareMonitor JSON Lines Helper
├── workload-helper/                AVX2 JSON Lines Helper
└── tests/CurveAlign.Tests/         xUnit 单元与集成测试
```

依赖只允许从外向内：

```mermaid
flowchart LR
    App[CurveAlign.App / WPF] --> Core[CurveAlign.Core]
    App --> Infra[CurveAlign.Infrastructure]
    Tools[CurveAlign.Tools] --> Core
    Tools --> Infra
    Infra --> Core
    Sensor[Sensor Helper] -. JSON Lines .-> Infra
    Workload[Workload Helper] -. JSON Lines .-> Infra
```

`Core` 不引用 WPF、Windows 注册表、进程 API 或文件系统。算法只能通过
`ICurveOptimizerBackend`、`IFrequencyLimitBackend`、`IVoltageProvider`、
`IWorkloadController` 和 `ICoreRankingProvider` 访问外部世界。

## 运行时组件

```mermaid
flowchart TB
    User --> Window[MainWindow.xaml]
    Window --> VM[MainViewModel]
    VM --> Engine[AlignmentEngine]
    Engine --> Ports[Core interfaces]
    Ports --> Mock[Deterministic Mock]
    Ports --> SMU[RyzenSmuCliBackend]
    Ports --> SensorClient[SensorHelperVoltageProvider]
    Ports --> WorkloadClient[AllLogicalWorkloadController]
    SMU --> Arca[Arca v0.3.0]
    SMU --> Legacy[Legacy v0.1.3]
    SensorClient --> SH[Sensor Helper]
    SH --> LHM[LibreHardwareMonitor]
    WorkloadClient --> WH[Workload Helper]
    VM --> Reports[ReportWriter]
    VM --> Logs[SessionLogger]
    Bundle[Embedded component bundle] --> Cache[Versioned verified cache]
    Cache --> Arca
    Cache --> Legacy
    Cache --> SH
    Cache --> WH
    Cache --> Runtime[Private .NET 8 x64 runtime]
```

WPF 使用 `MainViewModel` 管理产品状态。`AlignmentEngine` 发出强类型
`AlignmentEvent`，ViewModel 将其投递回 UI `SynchronizationContext`。停止使用
`CancellationToken`，目标电压档确认通过异步回调等待 UI 决策。

## 一次会话

1. 读取 Windows 拓扑和当前完整 CO 布局；
2. 如启用 FMax，实时读取原始值，应用目标值并读回；
3. 写入并验证全核心 CO=0；
4. 初始化并选择电压传感器；
5. 启动内置全线程负载或进入外部负载会话；
6. 逐核心建立双窗口基线，选择固定参考；
7. 搜索每核心 CO，按需生成目标电压档；
8. 停止内置负载；
9. 分别尝试恢复全核心 CO=0 与原始 FMax；
10. 只有恢复成功才导出成功结果。

CO 与 FMax 恢复使用 `CancellationToken.None`，用户停止不能取消恢复。

## 状态机

```mermaid
stateDiagram-v2
    [*] --> idle
    idle --> preflight
    preflight --> saving_initial_state
    saving_initial_state --> resetting_to_zero
    resetting_to_zero --> starting_sensor
    starting_sensor --> calibrating_sensor
    calibrating_sensor --> ranking_cores
    ranking_cores --> starting_workload
    starting_workload --> measuring_reference
    measuring_reference --> saving_result
    saving_result --> testing_core
    testing_core --> applying_candidate
    applying_candidate --> settling
    settling --> sampling
    sampling --> evaluating
    evaluating --> applying_candidate
    evaluating --> saving_result
    saving_result --> restoring_zero
    restoring_zero --> exporting
    exporting --> completed
    restoring_zero --> cancelled
    restoring_zero --> failed
```

任意活动状态的错误或取消都进入 `restoring_zero`。该历史名称同时承载 CO 与 FMax
两条恢复路径。

## 进程与信任边界

- WPF 主进程由应用清单请求管理员权限；
- SMU CLI 只允许固定读命令和 `--offset` / `--set-fmax` 两个写命令；
- 所有进程使用绝对路径、`UseShellExecute=false`、隐藏窗口、超时和退出码检查；
- Sensor Helper 是长生命周期 stdout JSON Lines 流；
- Workload Helper 使用 stdout 心跳和 stdin `stop`；
- 正式包把固定组件与共享 .NET 运行时内嵌在主 EXE，首次启动释放到按组件包 SHA-256
  命名的本机缓存；逐文件哈希不匹配、缺失或存在清单外文件时重建；
- 所有 framework-dependent 子进程显式使用该私有运行时并禁止多级运行时查找，
  不接受设置中的任意可执行路径，也不依赖系统安装的 .NET；
- PawnIO 必须由用户交互式安装。

## 持久化契约

`SettingsStore` 原子替换 `settings.json`，永不持久化 Hardware Mode 开启状态。
`ReportWriter` 保持 `schema_version: 1` 和原有 JSON/CSV 字段语义。公开字段改名、
删除或单位改变时必须提升 schema。

当前仍没有跨进程崩溃恢复或温度保护。全局单实例锁只防止两个 CurveAlign 进程同时
竞争 SMU，不能替代硬锁、断电或进程被强制终止后的恢复。
