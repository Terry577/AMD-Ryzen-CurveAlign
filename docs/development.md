# development · 开发资料节选 / Technical excerpts

## 常见修改路径

1. 在 `algorithm/` 中实现纯逻辑；
2. 为精确命中、交叉、下限、CO=0 过冲和继承回溯补单元测试；
3. 用 Mock 覆盖完成、停止和失败恢复；
4. 同步 `algorithm.md`、`safety.md` 和中英文 Changelog；
5. 若改变安全不变量，先新增 ADR。

实现 `domain.protocols.VoltageProvider`。新来源必须能够：

- 显式枚举和选择传感器；

- 提供单调时间与 UTC 时间；

- 在布局稳定后丢弃旧样本；

- 区分无效值、断流和进程退出；

只凭名称相似不能自动确认 Vcore。新增来源需保留独立对照验证工具和记录。

实现 `CurveOptimizerBackend`，如支持频率再单独实现 `FrequencyLimitBackend`。适配器
必须在后端边界重复校验值域、使用绝对路径、`shell=False`、隐藏窗口、超时、退出码
和完整读回。不要把上游 CLI 的其他写命令顺手暴露给产品。

新增或更新二进制时同时修改：

- `THIRD_PARTY_NOTICES.md`；

- `build_windows.ps1` 的存在性和哈希检查；

- 打包与解析回归测试；

- ADR、兼容性和安全文档。

- 中文键位于 `ui/i18n_zh.py`，英文键位于 `ui/i18n.py`；

- 两个目录必须保持完全相同的键集合；

- 不在业务逻辑中拼接只有一种语言的完整句子；

- 耗时操作通过 Worker/Signal，不阻塞 GUI 线程；

- 在 100%、125%、150% 和 200% 缩放概念下检查布局；

- 主窗口固定尺寸仍需在 1080p/150% 下完整显示八核心；

- 同步中英文截图和两个 Changelog。

## 文档变更

- 当前版本号和 UI 文案；

- Markdown 相对链接；

- Mermaid 代码块可在 GitHub 渲染；

- 中英文入口和 Changelog 同步；

- 不把历史 Phase 0 命令写成当前产品流程；

- 不把未接入的 `recovery_store.py` 描述为崩溃恢复能力；

- 不承诺温度保护、多实例锁或长期稳定性认证。
