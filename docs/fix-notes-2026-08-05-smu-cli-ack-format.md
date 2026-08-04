# fix-notes-2026-08-05-smu-cli-ack-format · 开发资料节选 / Technical excerpts

## 根因

不是服务器问题，也不是硬件问题——SMU 操作全部成功，是**客户端解析器不认得新版后端的输出**。

而客户端 `src/CurveAlign.Infrastructure/Smu/SmuOutputParser.cs` 的
`OffsetSetAcknowledgementRegex` 仍按 0.3.4 格式精确匹配（`offset to X.` 结尾）。

v0.7.1 默认走 combined 硬件状态路径（`ApplyAndReadHardwareStateAsync`，一次子进程调用完成
`--offset … --get-offsets-terse --set-fmax … --get-fmax`），该路径用
`ParseHardwareState` 逐行严格校验确认行。第一行就匹配失败 →
`BackendException: Combined SMU state response does not match the exact requested operation sequence.`

失败链条（`RemoteCalculationHardwareExecutor.cs`）：

1. 第一个测量动作应用 CO=0 / FMax 5225，重试一次，两次都解析失败 → operationError；
2. 恢复运行前状态走的是同一条 combined 路径，同样解析失败 → recoveryError；
3. 两个异常合成 `RemoteCalculationRecoveryException`，弹窗只显示外层消息，真因在内层
   `AggregateException`（会话日志 `logs/session-*.log` 里有完整堆栈）。

## 为什么测试没拦住

客户端单测里 mock 后端输出的字符串是手写的，和 regex 一起停留在旧格式、一起"通过"，
没有任何测试拿真实的 0.3.5 二进制对过输出。属于跨仓库契约断裂：smu-cli 改了 stdout
契约，客户端不知道。

## 后续建议（防止再犯）

1. 在 smu-cli 仓库的 README/契约文档里把 stdout 每行格式列为**发布契约**，改格式必须升
   minor 并通知客户端；
2. 客户端加一个用真实 smu-cli 二进制（或至少一份从其真实输出抓取的 golden file）的
   解析测试，而不是手写字符串；
3. 真机回归：装新包后跑一次完整计算，确认 combined apply / 恢复都正常。
