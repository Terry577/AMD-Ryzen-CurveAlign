# development · 开发资料节选 / Technical excerpts

## 解决方案结构

- `CurveAlign.Core`：领域模型、配置与通用硬件安全应用；

- `CurveAlign.Infrastructure`：SMU、传感器、拓扑、签名协议、云配置、缓存；

- `CurveAlign.Tools`：诊断工具；

- `workload-helper`：独立轻负载进程；

- `tests`：单元、协议、构建边界和文档测试。

## 架构规则

客户端没有计算引擎。添加功能时先判断它属于：

- **服务器决策**：候选、参考、搜索、阶段计划、完成条件、配置结果；

- **客户端执行**：签名验证、范围/拓扑、写入/读回、负载、原始窗口、恢复、显示；

- **共同合同**：版本化 DTO、规范化摘要、稳定错误码。

不要在 ViewModel、helper、报告解析或“临时兼容”分支复制服务器逻辑。服务不可用时 fail closed，
不提供离线算法。通用硬件安全范围放在明确的安全命名空间，不复用产品策略常量。

## 硬件代码

- 身份、核心和 CCD 来自 Arca；Windows 只提供逻辑亲和性；

- 所有写入用完整布局并读回；

- 先捕获运行前实际状态，再执行远端循环；

- 恢复不假设全零，不允许远端覆盖本地安全快照；

- Workload 与 Vcore stream 必须实现 `IAsyncDisposable`/`finally` 清理；
