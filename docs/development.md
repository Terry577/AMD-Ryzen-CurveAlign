# development · 开发资料节选 / Technical excerpts

## 解决方案结构

- `CurveAlign.Core`：领域模型、配置与通用硬件安全应用；

- `CurveAlign.Infrastructure`：SMU、传感器、拓扑、签名协议、云配置、缓存；

- `CurveAlign.Tools`：诊断工具；

- `tests`：固定 14 个关键安全、协议与产物边界场景。

## 架构规则

客户端没有计算引擎。添加功能时先判断它属于：

- **服务器决策**：候选、参考、搜索、阶段计划、完成条件、配置结果；

- **客户端执行**：签名验证、范围/拓扑、写入/读回、负载、原始窗口、恢复、显示；

- **共同合同**：版本化 DTO、规范化摘要、稳定错误码。

不要在 ViewModel、helper、报告解析或“临时兼容”分支复制服务器逻辑。服务不可用时 fail closed，
不提供离线算法。通用硬件安全范围放在明确的安全命名空间，不复用产品策略常量。

## 硬件代码

- CPU/SMU 描述来自 Arca `--info`；当前可操作 CO 数量和连续索引只来自
  `--get-offsets-terse`；不要重新引入 enabled/physical/fused-slot 写入门禁；

- 标准 FMax、CCD 数和标称核心数只来自服务器签名 CPU profile；客户端不得嵌入完整表；

- 主计算 `requestedFmaxMhz` 固定为 null，精简/详细主界面只读显示签名目录值；应用结果 FMax
  是独立玩家输入，写入后不得替换主计算目录值；

- Windows 只提供已分组的调度亲和性。只有调度物理核心数与紧凑 CO 数量相等时才按稳定顺序
  绑定，不得用逻辑编号除法或其它方式猜 SMT；

- 双 CCD profile 只允许完整标称布局或整颗 CCD 禁用后的半数布局进入自动计算；非对称布局
  保留手动访问并阻止自动负载；

- 所有写入用完整紧凑可操作布局并读回；

- 先捕获运行前实际状态，再执行远端循环；

- 恢复不假设全零，不允许远端覆盖本地安全快照；

- Workload 与 Vcore stream 必须实现 `IAsyncDisposable`/`finally` 清理；

- 重负载每逻辑处理器一个亲和 worker，BelowNormal，只使用 AVX2/FMA3 路径而不使用 AVX-512；
  分配 `64 MiB + 2 MiB/逻辑线程`，限制 128–512 MiB 且不超过可用物理内存 5%；

- 重负载 helper 必须以严格 ready/heartbeat/iterations 协议报告健康状态，并由父进程租约、
  Windows Job Object 和最终进程树强杀共同保证无孤儿进程；

- 十秒 25%/50%/75%/100% 分段预热是 `render_stability_v1` 合同；稳态前 UI 计时不得前进；
