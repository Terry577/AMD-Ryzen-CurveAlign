# fix-notes-2026-08-05-win10-numa-fallback · 开发资料节选 / Technical excerpts

## 根因

`src/CurveAlign.Infrastructure/Topology/WindowsTopology.cs` 的 NUMA 探测先试
`GetLogicalProcessorInformationEx(RelationNumaNodeEx = 6)`——这个请求值只有
Windows 11 / Server 2022+ 认识（用于取完整跨 group 亲和性）。代码预期老系统返回
87（ERROR_INVALID_PARAMETER）或 50（ERROR_NOT_SUPPORTED），然后回退到经典的
`RelationNumaNode = 1` 查询。
