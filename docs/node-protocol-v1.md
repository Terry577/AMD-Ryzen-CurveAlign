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

非终态 action 过期后新 evidence 返回 `409 calculation_action_expired`，但 cancel 仍允许用于恢复硬件。幂等响应为匹配新 request nonce 的临时重签名：payload、transcript、`issuedAt` 和 `expiresAt` 保持原值，不写 session、不延长 action/state 生命周期，也不新建 callback。

节点动作响应与主节点 `SignedCalculationAction` 字段及 canonical signature 完全相同。签名采用 ECDSA P-256、SHA-256、IEEE P1363 固定 64 字节格式；`serverKeyId` 是 SPKI DER 的 SHA-256。
