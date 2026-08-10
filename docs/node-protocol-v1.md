# node-protocol-v1 · 开发资料节选 / Technical excerpts

## Capabilities

`calculationProtocolVersion` 是节点支持的最高版本，供旧主节点保持单值兼容；新主节点必须读取 `supportedCalculationProtocolVersions` 并选择客户端与节点的交集。

主节点必须固定它在 assignment 时观察到的 `keyId` 和 SPKI 公钥，并把两者签入返回客户端的分派响应。客户端不能信任未经主节点签名的 capabilities。

## 客户端计算请求

- raw body hash 与 `X-CurveAlign-Content-SHA256`；

- start raw body hash 与 reservation 的 `startPayloadSha256`；

- start/evidence/cancel 的 schemaVersion 与 protocolVersion 都等于 assignment 的 `calculationProtocolVersion`；

- sessionId、sequence、actionTranscriptHash；

- canonical evidence payload SHA-256；

- 相同操作的幂等重试与不同 payload 的冲突。

等待证据的 deadline 由 Cloud/Node 逐字节相同的 Engine policy 计算。测量动作为
`issuedAt + settleMilliseconds + (sampleCount - 1) × sampleIntervalMilliseconds + 60 秒`；
人工确认为 `issuedAt + 600 秒`。服务端对升级前持久化 action 也从 decision 与 issuedAt 重算，
不信任旧版本较长的 `expiresAt`。非终态 action 过期后新 evidence 返回
`409 calculation_action_expired`，但客户端 cancel 仍允许用于硬件恢复。幂等响应匹配新的
request nonce 临时重签，并把旧状态的 `expiresAt` 校正为 policy deadline；payload、
transcript 和 `issuedAt` 不变，不延长 action/state 生命周期，也不新建 callback。

维护任务每 15 秒检查所有非终态 session。deadline 到达后，它在同一个 session keyed lock
内重新读取并确认当前 sequence、transcript 和 action，再调用
`Engine.Cancel(..., session_expired)`：当前步骤写入 `cancel` evidence，下一序号写入节点签名
`abort`，session 写成 `cancelled / session_expired`，完整 terminal callback 与状态一次原子
持久化后立即尝试回调。evidence、用户 cancel、控制撤销与 watchdog 的竞态只能有一个先获得
锁并生成终态，迟到 evidence 不能覆盖。callback 未 ACK 时 terminal session、assignment 和
原始 callback 永久保留并继续占用容量；只有 hash 匹配的 ACK 才释放。

节点动作响应与主节点 `SignedCalculationAction` 字段及 canonical signature 完全相同。签名采用 ECDSA P-256、SHA-256、IEEE P1363 固定 64 字节格式；`serverKeyId` 是 SPKI DER 的 SHA-256。
