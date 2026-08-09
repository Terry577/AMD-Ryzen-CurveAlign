# report-format · 开发资料节选 / Technical excerpts

## 电压证据

时间戳必须严格递增，电压为整数微伏，样本数与动作一致。客户端不得只上传平均值，也不得
使用请求 CO/FMax 替代实际读回。证据请求绑定 sequence、actionTranscriptHash、规范化
evidencePayloadSha256 和 capturedAt，并再次使用设备签名。

服务器保存原始样本和内部统计。返回客户端的完成结果可以省略大体积原始样本，避免把服务端
完整证据数据库复制回发行客户端。

## 本地报告

`reports/` 中 JSON/CSV/HTML/文本属于用户副本，可包含硬件快照、会话标识、服务器算法版本、
实际结果和恢复状态。格式可随客户端版本演进，读取方应忽略未知字段。
ReportWriter 的本地兼容载荷固定写入 `configuration.mode=hardware`；该字段不是
`RemoteCalculationSessionStartRequest.Mode` 或 `RemoteCalculationResult.Mode`。

- 不能产生下一服务器动作；

- 不能直接作为开机应用配置；

- 不能证明服务已确认未带回执的窗口；
