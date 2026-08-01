# report-format · 开发资料节选 / Technical excerpts

## `result.json`

发生不可恢复异常时 Worker 会记录失败日志并可能没有 `result.json`，因此 schema 内
不伪造一个“完成但恢复失败”的成功结果。

`detected_fmax_mhz` 是启动检测值；`session.pre_run_fmax_mhz` 是开始时再次读取的值。
二者都不应被推断为目录内 CPU 的恢复目标。`configuration.target_fmax_mhz` 是用户请求
的测试值，`session.test_fmax_mhz` 是固件实际读回并用于本轮测量/上传的值；固件钳位
时两者可以不同。收尾状态以 `restore_target_fmax_mhz`、`restored_fmax_mhz` 和
`restored_fmax_target` 为准。

代表电压按排序值两侧各删除 `floor(sample_count / 4)` 个样本，再对中间样本求均值。
裁剪始终对称，不会只删除单侧瞬态；原始样本、完整样本统计和最终代表值仍同时保留。

`reference` 为兼容读取保留 CCD0 参考。权威数据是 `ccd_references`：每个 CCD
使用自己的 CO `0` 双窗口 25% 双侧截尾均值。目标电压档也带 `ccd_id`，不能把 CCD0
参考或某一档目标当作另一 CCD 的目标。

参考核心的 `results[].measurements` 可能直接复用同一排名基线；这不会改变本地
样本内容。云端映射会先发送一次 `ranking_baseline` 电压序列，再把复用的
`alignment_final` 标为 `carriedForward` 且样本数组为空，避免重复传输。

- 核心、候选 CO、捕获时间；

- 代表电压、参考电压、绝对误差；

- 样本数、最小/最大值、均值、中位数、截尾均值、标准差；

- 平均/最大采样间隔；

- 完整原始样本数组。每个 JSON 样本还包含 `sequence`、`update_sequence` 和
  `value_changed`，用于区分流序号、传感器更新序号以及值是否发生变化。

以上是本地报告契约。若一次统计检查失败后成功重试，`CandidateMeasurement` 只保留
最终成功窗口；被重试替代的失败窗口只可能出现在运行日志事件中，不属于完成结果的
原始样本。

参考核心可能复用对齐基线测量。默认电压档在体质检验前独立测量，每个 CCD 只让一个
测量核心携带原始 `measurements`；目标电压档则只保留实际搜索过的测量，因此并非
每个 profile result 都拥有原始 `measurements`。

启用负压极限测试时，每个 CCD 在最终对齐完成后，以最终完整 CO 布局重新测量一次
内部起点。该数组保存这一步的完整布局、代表电压和实际候选，供运行过程、诊断和
经同意上传使用；它不是额外的用户可选最终配置，也不会替代 `results`。

每个 CCD 都有一项 `is_default_profile: true`，其完整布局固定为所有核心 CO=0；
`target_voltage_v` 是在体质检验和对齐前写入该布局后测得的当前 CCD 基准电压。
只有实际运行轻负载的测量核心带测量值，其余核心的 `measured_voltage_v` 为
`null`。该档只用于记录和结果应用，不作为排名、对齐或极限步进的输入。若启用极限
负压测试，后续目标档仍以 `aligned_starting_profiles` 记录的最终对齐布局和重新
测得的参考电压作为内部起点，如 `1.2000 V`、`1.1800 V`。

每个 profile result 记录核心、CO、测量电压、目标、电压差、状态和本档候选。
多 CCD 会话按同步轮次写入：先记录全部 CCD 的默认档，再依次记录本轮 CCD0、CCD1
目标档；只有整轮完成后才共同进入下一档，因此每个 CCD 的 profile 数量一致。

## CSV

每个默认对齐候选一行，包含核心、排名、CO、捕获时间、统计值、采样间隔和绝对误差。
`zero_offset_baselines`、`ranking_baselines` 与目标电压档候选的完整细节只保留在
JSON；后者位于 `voltage_profiles[].results[].measurements`。

每个默认对齐原始样本一行，包含核心、排名、候选 CO、单调时间、UTC 时间、电压、
传感器 ID 和 Provider。该文件可能很大；CO=0 与排名基线仍需读取 `result.json`。

每个档位、每个核心一行：

## Schema 兼容

CurveAlign Release 本身不迁移旧 `settings.json`，但报告是用户可能长期保存和分析的
公共输出：

1. 在 `schema_version: 2` 内只能增加可选字段或保持旧字段语义；
2. 删除、改名、改变类型/单位或重解释字段时提升 schema 版本；
3. 同步 JSON、CSV、测试、本文件、产品指南和中英文 Changelog；
4. 解析器必须先检查 `schema_version`，不能仅依据应用版本猜测格式；
5. 不允许写入 NaN/Infinity；无有效值使用 `null`。
