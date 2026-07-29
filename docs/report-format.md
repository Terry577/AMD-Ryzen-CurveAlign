# report-format · 开发资料节选 / Technical excerpts

## `result.json`

发生不可恢复异常时 Worker 会记录失败日志并可能没有 `result.json`，因此 schema 内
不伪造一个“完成但恢复失败”的成功结果。

`detected_fmax_mhz` 是启动检测值；`session.original_fmax_mhz` 才是开始时重新读取并用于
恢复的值。

`reference` 为兼容读取保留 CCD0 参考。权威数据是 `ccd_references`：每个 CCD
使用自己的 CO `0` 双窗口 10% 截尾均值。目标电压档也带 `ccd_id`，不能把 CCD0
参考或某一档目标当作另一 CCD 的目标。

- 核心、候选 CO、捕获时间；

- 代表电压、参考电压、绝对误差；

- 样本数、最小/最大值、均值、中位数、截尾均值、标准差；

- 平均/最大采样间隔；

参考核心可能复用对齐基线测量。默认电压档在体质检验前独立测量，每个 CCD 只让一个
测量核心携带原始 `measurements`；目标电压档则只保留实际搜索过的测量，因此并非
每个 profile result 都拥有原始 `measurements`。

第一项为 `is_default_profile: true`，其完整布局固定为所有核心 CO=0；
`target_voltage_v` 是在体质检验和对齐前写入该布局后测得的当前 CCD 基准电压。
只有实际运行轻负载的测量核心带测量值，其余核心的 `measured_voltage_v` 为
`null`。该档只用于记录和结果应用，不作为排名、对齐或极限步进的输入。若启用极限
负压测试，后续目标档仍以最终对齐后的完整 CO 布局和重新测得的参考电压作为内部
起点，如 `1.2000 V`、`1.1800 V`；这个内部对齐起点不会重复写入结果列表。

每个 profile result 记录核心、CO、测量电压、目标、电压差、状态和本档候选。
多 CCD 会话按同步轮次写入：先记录全部 CCD 的默认档，再依次记录本轮 CCD0、CCD1
目标档；只有整轮完成后才共同进入下一档，因此每个 CCD 的 profile 数量一致。

## CSV

每个默认对齐候选一行，包含核心、排名、CO、捕获时间、统计值、采样间隔和绝对误差。
目标电压档候选的完整细节保留在 JSON 的 `voltage_profiles[].results[].measurements`。

每个默认对齐原始样本一行，包含核心、排名、候选 CO、单调时间、UTC 时间、电压、
传感器 ID 和 Provider。该文件可能很大。

每个档位、每个核心一行：

## Schema 兼容

CurveAlign Release 本身不迁移旧 `settings.json`，但报告是用户可能长期保存和分析的
公共输出：

1. 在 `schema_version: 2` 内只能增加可选字段或保持旧字段语义；
2. 删除、改名、改变类型/单位或重解释字段时提升 schema 版本；
3. 同步 JSON、CSV、测试、本文件、产品指南和中英文 Changelog；
4. 解析器必须先检查 `schema_version`，不能仅依据应用版本猜测格式；
5. 不允许写入 NaN/Infinity；无有效值使用 `null`。
