# development · 开发资料节选 / Technical excerpts

## 修改路径

- 算法：`CurveAlign.Core/Algorithm`，不得引入 WPF 或具体适配器；

- SMU：`CurveAlign.Infrastructure/Smu`；

- 负载：`CurveAlign.Infrastructure/Workload`；

- 设置与报告：`CurveAlign.Infrastructure/Persistence`；

- 结果应用领域服务：`CurveAlign.Core/Application`；

- DeviceId：`CurveAlign.Infrastructure/Identity`；

- 普通测试数据、队列、传输与访问门禁：`CurveAlign.Infrastructure/Cloud`；

- 阻断诊断合同、清洗、有界队列、签名传输与回执验证：
  `ClientDiagnostic*.cs` 和 `ServerResponseVerifier.cs`；

UI 修改后在 Windows 运行：

截图模式不会触发开始命令或硬件写入。

## 测试原则

- 值域、统计、匹配、目标档、状态转换使用纯单元测试；

- Mock 会话覆盖完成、停止、异常和恢复；

- 解析器使用固定协议字符串；

- 设置和报告测试公共 wire/schema 契约；

- 应用配置测试机器/拓扑绑定、结果筛选、完整双 CCD 档、写入读回及 CO/FMax 独立
  回滚、实测电压归因和计划任务实际状态；

- 访问测试覆盖精确版本/类型/HardwareId、签名请求与响应、时间戳、nonce 重放和
  离线 fail closed；还应覆盖普通启动、真实计算、硬件冒烟测试、手动应用 CO/FMax
  和无界面开机写入的所有调用点；

- Helper 在 Windows Release 构建并进行协议冒烟；

- 真实写入只允许维护者在专用机器人工安排，CI 永不写硬件。
