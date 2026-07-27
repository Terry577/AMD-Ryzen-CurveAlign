# development · 开发资料节选 / Technical excerpts

## 修改路径

- 算法：`CurveAlign.Core/Algorithm`，不得引入 WPF 或具体适配器；

- SMU：`CurveAlign.Infrastructure/Smu`；

- 传感器：`CurveAlign.Infrastructure/Sensors`；

- 负载：`CurveAlign.Infrastructure/Workload`；

- 设置与报告：`CurveAlign.Infrastructure/Persistence`；

UI 修改后在 Windows 运行：

截图模式只展示 Dry Run，不执行硬件写入。

## 测试原则

- 值域、统计、匹配、目标档、状态转换使用纯单元测试；

- Mock 会话覆盖完成、停止、异常和恢复；

- 解析器使用固定协议字符串；

- 设置和报告测试公共 wire/schema 契约；

- Helper 在 Windows Release 构建并进行协议冒烟；

- 真实写入只允许维护者在专用机器人工安排，CI 永不写硬件。
